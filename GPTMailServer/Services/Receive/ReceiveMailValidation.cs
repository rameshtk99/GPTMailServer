using System.Net;
using System.Net.Sockets;
using DnsClient;

namespace GPTMailServer.Services.Receive
{
    public class ReceiveMailValidation
    {
        // ===============================< SPF or domain Checking  start  >===================================================================

        public async Task<bool> ValidateSPF(string senderDomain, string clientIP)
        {
            try
            {
                // 🔎 Get SPF Record of Sender Domain
                string? spfRecord = await GetSpfRecordAsync(senderDomain);
                if (string.IsNullOrEmpty(spfRecord))
                {
                    Console.WriteLine($"⚠️ No SPF record found for {senderDomain}");
                    return false;
                }

                Console.WriteLine($"📜 SPF Record for {senderDomain}: {spfRecord}");

                // 🔎 Validate Client IP Against SPF Mechanisms
                var spfResult = await CheckHostAsync(clientIP, senderDomain, spfRecord, new HashSet<string>());

                return spfResult == SpfQualifier.Pass;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"⚠️ SPF Validation Error: {ex.Message}");
                return false;
            }
        }

        private async Task<SpfQualifier> CheckHostAsync(string clientIP, string senderDomain, string spfRecord, HashSet<string> checkedDomains)
        {
            try
            {
                if (checkedDomains.Contains(senderDomain))
                {
                    Console.WriteLine($"🔄 Loop detected for {senderDomain}, skipping...");
                    return SpfQualifier.Neutral;
                }
                checkedDomains.Add(senderDomain);

                var mechanisms = spfRecord.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1);

                foreach (var mechanism in mechanisms)
                {
                    Console.WriteLine($"🔍 Checking SPF Mechanism: {mechanism}");

                    if (mechanism.StartsWith("ip4:") || mechanism.StartsWith("ip6:"))
                    {
                        string ipRange = mechanism.Split(':')[1];
                        if (IsIpMatch(clientIP, ipRange))
                        {
                            return SpfQualifier.Pass;
                        }
                    }
                    else if (mechanism.StartsWith("include:"))
                    {
                        string includeDomain = mechanism.Split(':')[1];
                        string? includeSpf = await GetSpfRecordAsync(includeDomain);
                        if (!string.IsNullOrEmpty(includeSpf))
                        {
                            var includeResult = await CheckHostAsync(clientIP, includeDomain, includeSpf, checkedDomains);
                            if (includeResult == SpfQualifier.Pass)
                                return SpfQualifier.Pass;
                        }
                    }
                    else if (mechanism.StartsWith("ptr:"))
                    {
                        var expectedDomain = mechanism.Substring(4);
                        var reverseDns = await ResolvePtrRecordAsync(clientIP);

                        if (!string.IsNullOrEmpty(reverseDns))
                        {
                            expectedDomain = expectedDomain.Trim().ToLower();
                            reverseDns = reverseDns.Trim().ToLower();

                            expectedDomain = expectedDomain.TrimEnd('.');
                            reverseDns = reverseDns.TrimEnd('.');

                            if (!reverseDns.EndsWith(expectedDomain))
                            {
                                return SpfQualifier.Fail;
                            }

                            int position = reverseDns.Length - expectedDomain.Length;
                            if (position > 0 && reverseDns[position - 1] != '.')
                            {
                                return SpfQualifier.Fail;
                            }

                            return SpfQualifier.Pass;

                        }
                    }
                    else if (mechanism.StartsWith("redirect="))
                    {
                        string redirectDomain = mechanism.Split('=')[1];
                        Console.WriteLine($"🔄 Redirecting SPF check to: {redirectDomain}");

                        string? redirectSpf = await GetSpfRecordAsync(redirectDomain);
                        if (!string.IsNullOrEmpty(redirectSpf))
                        {
                            return await CheckHostAsync(clientIP, redirectDomain, redirectSpf, checkedDomains);
                        }
                    }

                    else if (mechanism == "~all") return SpfQualifier.SoftFail;
                    else if (mechanism == "-all") return SpfQualifier.Fail;
                    else if (mechanism == "?all") return SpfQualifier.Neutral;
                }

                return SpfQualifier.Neutral;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error in SPF processing: {ex.Message}");
                return SpfQualifier.Fail;
            }
        }

        private async Task<string?> GetSpfRecordAsync(string domain)
        {
            try
            {
                var lookup = new LookupClient();
                var result = await lookup.QueryAsync(domain, QueryType.TXT);
                var spfRecords = result.Answers.TxtRecords()
                    .SelectMany(record => record.Text)
                    .Where(text => text.StartsWith("v=spf1"));

                return spfRecords.FirstOrDefault();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"⚠️ DNS Lookup failed for {domain}: {ex.Message}");
                return null;
            }
        }

        private bool IsIpMatch(string clientIP, string ipCidr)
        {
            try
            {
                var parts = ipCidr.Split('/');
                var ip = IPAddress.Parse(parts[0]);
                var prefixLength = parts.Length > 1 ? int.Parse(parts[1]) : ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;

                byte[] ipBytes = ip.GetAddressBytes();
                byte[] clientBytes = IPAddress.Parse(clientIP).GetAddressBytes();

                if (ipBytes.Length != clientBytes.Length)
                    return false;

                int mask = unchecked((int)(0xFFFFFFFF << 32 - prefixLength));
                return (BitConverter.ToInt32(ipBytes.Reverse().ToArray(), 0) & mask) ==
                       (BitConverter.ToInt32(clientBytes.Reverse().ToArray(), 0) & mask);
            }
            catch
            {
                return false;
            }
        }

        private async Task<string> ResolvePtrRecordAsync(string ip)
        {
            try
            {
                //var lookup = new LookupClient();
                var lookup = new LookupClient(new IPEndPoint(IPAddress.Parse("8.8.8.8"), 53));
                var reverseIp = string.Join(".", ip.Split('.').Reverse()) + ".in-addr.arpa";
                var result = await lookup.QueryAsync(reverseIp, QueryType.PTR);


                var ptrRecord = result.Answers.PtrRecords().FirstOrDefault();
                if (ptrRecord != null)
                {
                    Console.WriteLine($"PTR Record Found: {ptrRecord.PtrDomainName}");

                    return ptrRecord.PtrDomainName.Value;
                }
                else
                {
                    Console.WriteLine($"PTR Record not Found.");
                    return string.Empty;
                }

            }
            catch (Exception ex)
            {
                Console.WriteLine($"⚠️ PTR Lookup failed for {ip}: {ex.Message}");
                return string.Empty;
            }
        }

        public enum SpfQualifier
        {
            Pass,
            Fail,
            SoftFail,
            Neutral
        }


        //==============================================<SPF Checking End >======================================================

        //==============================================<DNS Checking Start >======================================================

        //public async Task<bool> ValidateDNS(string senderDomain, string clientIP)
        //public async Task<bool> ValidateDNS(string domain, string clientIP)
        //{
        //    try
        //    {
        //        // Step 1: Reverse Lookup (IP → Domain)
        //        string? reverseDomain = await ReverseDnsLookup(clientIP);
        //        Console.WriteLine($"🔎 Reverse Lookup: {clientIP} → {reverseDomain}");

        //        if (string.IsNullOrEmpty(reverseDomain)) return false;

        //        // Step 2: Forward Lookup (Domain → IP)
        //        var forwardIPs = await ForwardDnsLookup(reverseDomain);
        //        Console.WriteLine($"🔎 Forward Lookup: {reverseDomain} → {string.Join(", ", forwardIPs)}");

        //        // Step 3: Validate if the original IP is in the forward lookup results
        //        return forwardIPs.Contains(clientIP);
        //    }
        //    catch (Exception ex)
        //    {
        //        Console.WriteLine($"⚠️ Error: {ex.Message}");
        //        return false;
        //    }
        //}

        //// Reverse DNS Lookup (IP → Domain)
        //public static async Task<string?> ReverseDnsLookup(string ip)
        //{
        //    try
        //    {
        //        IPHostEntry entry = await Dns.GetHostEntryAsync(ip);
        //        return entry.HostName;
        //    }
        //    catch (SocketException)
        //    {
        //        return null; // No PTR record found
        //    }
        //}

        //// Forward DNS Lookup (Domain → IPs)
        //public static async Task<string[]> ForwardDnsLookup(string domain)
        //{
        //    try
        //    {
        //        LookupClient lookup = new LookupClient();
        //        var result = await lookup.QueryAsync(domain, QueryType.A);

        //        return result.Answers.ARecords()
        //            .Select(record => record.Address.ToString())
        //            .ToArray();
        //    }
        //    catch (Exception)
        //    {
        //        return Array.Empty<string>();
        //    }
        //}
        //==============================================<DNS Checking End >======================================================


    }
}
