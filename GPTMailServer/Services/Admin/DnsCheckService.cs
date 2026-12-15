using GPTMailServer.Models.ViewModel;
using GPTMailServer.Options;
using GPTMailServer.Services.Smtp;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Services.Admin
{
    /// <summary>
    /// The DNS records a client must publish for a hosted domain, and a live check of what DNS answers now.
    /// </summary>
    public class DnsCheckService
    {
        private readonly IDnsQuery _dns;
        private readonly SmtpOptions _smtp;

        public DnsCheckService(IDnsQuery dns, IOptions<SmtpOptions> smtp)
        {
            _dns = dns;
            _smtp = smtp.Value;
        }

        private string MailHost => string.IsNullOrWhiteSpace(_smtp.HostName) ? _smtp.Domain : _smtp.HostName.Trim().TrimEnd('.');

        public IReadOnlyList<DnsRecordRow> ExpectedRecords(string domain, string selector, string? publicKey)
        {
            var rows = new List<DnsRecordRow>
            {
                new("MX", domain, $"10 {MailHost}", "Mail for this domain comes to this server."),
                new("TXT", domain, "v=spf1 mx -all", "SPF: only this server may send mail for the domain."),
            };

            if (!string.IsNullOrEmpty(publicKey))
            {
                rows.Add(new("TXT", $"{selector}._domainkey.{domain}", DkimKeyService.DnsRecordValue(publicKey), "DKIM: lets receivers check the signature."));
            }

            rows.Add(new("TXT", $"_dmarc.{domain}", $"v=DMARC1; p=quarantine; rua=mailto:postmaster@{domain}", "DMARC: what receivers do with mail that fails SPF and DKIM."));
            return rows;
        }

        public async Task<IReadOnlyList<DnsCheckRow>> CheckAsync(string domain, string selector, string? publicKey, CancellationToken ct = default)
        {
            var mx = CheckMxAsync(domain, ct);
            var spf = CheckSpfAsync(domain, ct);
            var dkim = CheckDkimAsync(domain, selector, publicKey, ct);
            var dmarc = CheckDmarcAsync(domain, ct);
            return await Task.WhenAll(mx, spf, dkim, dmarc);
        }

        private async Task<DnsCheckRow> CheckMxAsync(string domain, CancellationToken ct)
        {
            var (status, records) = await _dns.GetMxAsync(domain, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                return new("MX", domain, DnsCheckStatus.Error, string.Empty, "DNS did not answer. Try again in a minute.");
            }

            if (records.Count == 0)
            {
                return new("MX", domain, DnsCheckStatus.Missing, string.Empty, $"No MX record. Add one pointing to {MailHost}.");
            }

            var found = string.Join(", ", records.OrderBy(r => r.Preference).Select(r => $"{r.Preference} {r.Host}"));
            var lowest = records.OrderBy(r => r.Preference).First();
            if (string.Equals(lowest.Host, MailHost, StringComparison.OrdinalIgnoreCase))
            {
                return new("MX", domain, DnsCheckStatus.Ok, found, "Mail comes to this server.");
            }

            return records.Any(r => string.Equals(r.Host, MailHost, StringComparison.OrdinalIgnoreCase))
                ? new("MX", domain, DnsCheckStatus.Warning, found, $"{MailHost} is listed, but another server has a better (lower) number and gets the mail first.")
                : new("MX", domain, DnsCheckStatus.Missing, found, $"The MX points elsewhere. Change it to {MailHost}.");
        }

        private async Task<DnsCheckRow> CheckSpfAsync(string domain, CancellationToken ct)
        {
            var (status, records) = await _dns.GetTxtAsync(domain, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                return new("TXT", domain, DnsCheckStatus.Error, string.Empty, "DNS did not answer. Try again in a minute.");
            }

            var spf = records.Where(r => r.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)).ToList();
            if (spf.Count == 0)
            {
                return new("TXT", domain, DnsCheckStatus.Missing, string.Empty, "No SPF record. Add \"v=spf1 mx -all\".");
            }

            if (spf.Count > 1)
            {
                return new("TXT", domain, DnsCheckStatus.Warning, string.Join(" | ", spf), "There are two SPF records; receivers treat that as an error. Keep one.");
            }

            var value = spf[0];
            var terms = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var coversServer = terms.Any(t => t.Equals("mx", StringComparison.OrdinalIgnoreCase) || t.Equals("+mx", StringComparison.OrdinalIgnoreCase)
                || t.Equals($"a:{MailHost}", StringComparison.OrdinalIgnoreCase) || t.Equals($"mx:{domain}", StringComparison.OrdinalIgnoreCase));
            return coversServer
                ? new("TXT", domain, DnsCheckStatus.Ok, value, "SPF allows this server.")
                : new("TXT", domain, DnsCheckStatus.Warning, value, "SPF exists but may not allow this server. Add \"mx\" to it.");
        }

        private async Task<DnsCheckRow> CheckDkimAsync(string domain, string selector, string? publicKey, CancellationToken ct)
        {
            var host = $"{selector}._domainkey.{domain}";
            if (string.IsNullOrEmpty(publicKey))
            {
                return new("TXT", host, DnsCheckStatus.Missing, string.Empty, "This domain has no DKIM key yet. Create one first.");
            }

            var (status, records) = await _dns.GetTxtAsync(host, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                return new("TXT", host, DnsCheckStatus.Error, string.Empty, "DNS did not answer. Try again in a minute.");
            }

            var dkim = records.FirstOrDefault(r => r.Contains("p=", StringComparison.Ordinal));
            if (dkim == null)
            {
                return new("TXT", host, DnsCheckStatus.Missing, string.Empty, "No DKIM record. Publish the value shown above.");
            }

            var published = ExtractTag(dkim, "p");
            var shown = Shorten(dkim);
            return string.Equals(published, publicKey, StringComparison.Ordinal)
                ? new("TXT", host, DnsCheckStatus.Ok, shown, "DKIM key matches.")
                : new("TXT", host, DnsCheckStatus.Missing, shown, "The published key is different from this domain's key. Replace it with the value shown above.");
        }

        private async Task<DnsCheckRow> CheckDmarcAsync(string domain, CancellationToken ct)
        {
            var host = $"_dmarc.{domain}";
            var (status, records) = await _dns.GetTxtAsync(host, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                return new("TXT", host, DnsCheckStatus.Error, string.Empty, "DNS did not answer. Try again in a minute.");
            }

            var dmarc = records.FirstOrDefault(r => r.StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase));
            return dmarc == null
                ? new("TXT", host, DnsCheckStatus.Missing, string.Empty, "No DMARC record. Add the value shown above.")
                : new("TXT", host, DnsCheckStatus.Ok, dmarc, "DMARC is published.");
        }

        /// <summary>Reads one tag (such as p=) from a DKIM record, ignoring spaces that DNS tools add when splitting long values.</summary>
        internal static string ExtractTag(string record, string tag)
        {
            foreach (var part in record.Split(';'))
            {
                var pieces = part.Split('=', 2);
                if (pieces.Length == 2 && pieces[0].Trim().Equals(tag, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Concat(pieces[1].Where(c => !char.IsWhiteSpace(c)));
                }
            }

            return string.Empty;
        }

        private static string Shorten(string value) => value.Length <= 80 ? value : value[..77] + "...";
    }
}
