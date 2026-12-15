using System.Net;
using System.Net.Sockets;

namespace GPTMailServer.Services.Smtp
{
    public enum SpfResult
    {
        None,
        Neutral,
        Pass,
        Fail,
        SoftFail,
        TempError,
        PermError
    }

    public interface ISpfValidator
    {
        Task<SpfResult> CheckAsync(IPAddress clientIp, string senderDomain, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// SPF check (RFC 7208) supporting all, ip4, ip6, a, mx, include, exists-free records and redirect,
    /// with the 10 DNS-lookup limit. Macros and ptr are not evaluated (ptr is treated as no match, as the RFC advises).
    /// </summary>
    public class SpfValidator : ISpfValidator
    {
        private const int MaxDnsLookups = 10;
        private readonly IDnsQuery _dns;

        public SpfValidator(IDnsQuery dns)
        {
            _dns = dns;
        }

        public async Task<SpfResult> CheckAsync(IPAddress clientIp, string senderDomain, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(senderDomain))
            {
                return SpfResult.None;
            }

            if (clientIp.IsIPv4MappedToIPv6)
            {
                clientIp = clientIp.MapToIPv4();
            }

            var lookups = new LookupCounter();
            try
            {
                return await CheckHostAsync(clientIp, senderDomain.Trim().TrimEnd('.').ToLowerInvariant(), lookups, 0, cancellationToken);
            }
            catch (SpfPermErrorException)
            {
                return SpfResult.PermError;
            }
        }

        private async Task<SpfResult> CheckHostAsync(IPAddress ip, string domain, LookupCounter lookups, int depth, CancellationToken ct)
        {
            if (depth > MaxDnsLookups)
            {
                throw new SpfPermErrorException();
            }

            var (status, txt) = await _dns.GetTxtAsync(domain, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                return SpfResult.TempError;
            }

            var spf = txt.Where(t => t.Equals("v=spf1", StringComparison.OrdinalIgnoreCase)
                                  || t.StartsWith("v=spf1 ", StringComparison.OrdinalIgnoreCase)).ToList();
            if (spf.Count == 0)
            {
                return SpfResult.None;
            }

            if (spf.Count > 1)
            {
                return SpfResult.PermError;
            }

            var terms = spf[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            string? redirect = null;

            foreach (var rawTerm in terms)
            {
                var term = rawTerm.Trim();
                if (term.StartsWith("redirect=", StringComparison.OrdinalIgnoreCase))
                {
                    redirect = term["redirect=".Length..];
                    continue;
                }

                if (term.Contains('=') && !term.Contains(':'))
                {
                    continue; // unknown modifier such as exp=
                }

                var qualifier = SpfResult.Pass;
                switch (term[0])
                {
                    case '+': term = term[1..]; break;
                    case '-': qualifier = SpfResult.Fail; term = term[1..]; break;
                    case '~': qualifier = SpfResult.SoftFail; term = term[1..]; break;
                    case '?': qualifier = SpfResult.Neutral; term = term[1..]; break;
                }

                var (name, value, cidr4, cidr6) = SplitMechanism(term);
                bool matched;
                switch (name)
                {
                    case "all":
                        matched = true;
                        break;
                    case "ip4":
                        matched = ip.AddressFamily == AddressFamily.InterNetwork && MatchesCidr(ip, value, 32);
                        break;
                    case "ip6":
                        matched = ip.AddressFamily == AddressFamily.InterNetworkV6 && MatchesCidr(ip, value, 128);
                        break;
                    case "a":
                        lookups.Use();
                        matched = await MatchesHostAsync(ip, string.IsNullOrEmpty(value) ? domain : value, cidr4, cidr6, ct);
                        break;
                    case "mx":
                        lookups.Use();
                        matched = await MatchesMxAsync(ip, string.IsNullOrEmpty(value) ? domain : value, cidr4, cidr6, ct);
                        break;
                    case "include":
                        lookups.Use();
                        var inner = await CheckHostAsync(ip, value, lookups, depth + 1, ct);
                        if (inner == SpfResult.TempError) return SpfResult.TempError;
                        if (inner == SpfResult.PermError || inner == SpfResult.None) return SpfResult.PermError;
                        matched = inner == SpfResult.Pass;
                        break;
                    case "exists":
                        lookups.Use();
                        var (existsStatus, addresses) = await _dns.GetAddressesAsync(value, ct);
                        if (existsStatus == DnsStatus.TemporaryFailure) return SpfResult.TempError;
                        matched = addresses.Any(a => a.AddressFamily == AddressFamily.InterNetwork);
                        break;
                    case "ptr":
                        lookups.Use();
                        matched = false;
                        break;
                    default:
                        return SpfResult.PermError;
                }

                if (matched)
                {
                    return qualifier;
                }
            }

            if (redirect != null)
            {
                lookups.Use();
                var result = await CheckHostAsync(ip, redirect.ToLowerInvariant(), lookups, depth + 1, ct);
                return result == SpfResult.None ? SpfResult.PermError : result;
            }

            return SpfResult.Neutral;
        }

        private async Task<bool> MatchesHostAsync(IPAddress ip, string host, int cidr4, int cidr6, CancellationToken ct)
        {
            var (status, addresses) = await _dns.GetAddressesAsync(host, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                throw new SpfPermErrorException();
            }

            return addresses.Any(a => a.AddressFamily == ip.AddressFamily
                && SameNetwork(ip, a, a.AddressFamily == AddressFamily.InterNetwork ? cidr4 : cidr6));
        }

        private async Task<bool> MatchesMxAsync(IPAddress ip, string domain, int cidr4, int cidr6, CancellationToken ct)
        {
            var (status, mx) = await _dns.GetMxAsync(domain, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                throw new SpfPermErrorException();
            }

            foreach (var host in mx.Take(10))
            {
                if (await MatchesHostAsync(ip, host.Host, cidr4, cidr6, ct))
                {
                    return true;
                }
            }

            return false;
        }

        private static (string Name, string Value, int Cidr4, int Cidr6) SplitMechanism(string term)
        {
            var lower = term.ToLowerInvariant();
            string name;
            string rest;
            var colon = lower.IndexOf(':');
            var slash = lower.IndexOf('/');

            if (colon >= 0 && (slash < 0 || colon < slash))
            {
                name = lower[..colon];
                rest = lower[(colon + 1)..];
            }
            else if (slash >= 0)
            {
                name = lower[..slash];
                rest = lower[slash..];
            }
            else
            {
                return (lower, string.Empty, 32, 128);
            }

            if (name is "ip4" or "ip6")
            {
                return (name, rest, 32, 128);
            }

            var cidr4 = 32;
            var cidr6 = 128;
            var cidrStart = rest.IndexOf('/');
            if (cidrStart >= 0)
            {
                var cidrPart = rest[cidrStart..];
                rest = rest[..cidrStart];
                var pieces = cidrPart.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (pieces.Length > 0 && int.TryParse(pieces[0], out var c4)) cidr4 = c4;
                if (pieces.Length > 1 && int.TryParse(pieces[1], out var c6)) cidr6 = c6;
            }

            return (name, rest, cidr4, cidr6);
        }

        internal static bool MatchesCidr(IPAddress ip, string network, int defaultPrefix)
        {
            var parts = network.Split('/');
            if (!IPAddress.TryParse(parts[0], out var net))
            {
                throw new SpfPermErrorException();
            }

            var prefix = defaultPrefix;
            if (parts.Length > 1 && (!int.TryParse(parts[1], out prefix) || prefix < 0 || prefix > defaultPrefix))
            {
                throw new SpfPermErrorException();
            }

            return net.AddressFamily == ip.AddressFamily && SameNetwork(ip, net, prefix);
        }

        internal static bool SameNetwork(IPAddress a, IPAddress b, int prefix)
        {
            var ab = a.GetAddressBytes();
            var bb = b.GetAddressBytes();
            if (ab.Length != bb.Length)
            {
                return false;
            }

            prefix = Math.Clamp(prefix, 0, ab.Length * 8);
            var fullBytes = prefix / 8;
            for (var i = 0; i < fullBytes; i++)
            {
                if (ab[i] != bb[i]) return false;
            }

            var remaining = prefix % 8;
            if (remaining == 0)
            {
                return true;
            }

            var mask = (byte)(0xFF << (8 - remaining));
            return (ab[fullBytes] & mask) == (bb[fullBytes] & mask);
        }

        private sealed class LookupCounter
        {
            private int _count;

            public void Use()
            {
                if (++_count > MaxDnsLookups)
                {
                    throw new SpfPermErrorException();
                }
            }
        }

        private sealed class SpfPermErrorException : Exception
        {
        }
    }
}
