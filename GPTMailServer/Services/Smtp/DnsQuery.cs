using System.Net;
using DnsClient;
using DnsClient.Protocol;

namespace GPTMailServer.Services.Smtp
{
    public sealed record MxHost(string Host, int Preference);

    public enum DnsStatus
    {
        Ok,
        NotFound,
        TemporaryFailure
    }

    /// <summary>The few DNS lookups the mail server needs, behind an interface so tests can supply answers.</summary>
    public interface IDnsQuery
    {
        Task<(DnsStatus Status, IReadOnlyList<string> Records)> GetTxtAsync(string domain, CancellationToken cancellationToken = default);
        Task<(DnsStatus Status, IReadOnlyList<MxHost> Records)> GetMxAsync(string domain, CancellationToken cancellationToken = default);
        Task<(DnsStatus Status, IReadOnlyList<IPAddress> Records)> GetAddressesAsync(string host, CancellationToken cancellationToken = default);
    }

    public class DnsQuery : IDnsQuery
    {
        private readonly ILookupClient _lookup;

        public DnsQuery()
            : this(new LookupClient(new LookupClientOptions { UseCache = true, Timeout = TimeSpan.FromSeconds(5), Retries = 2 }))
        {
        }

        public DnsQuery(ILookupClient lookup)
        {
            _lookup = lookup;
        }

        public async Task<(DnsStatus Status, IReadOnlyList<string> Records)> GetTxtAsync(string domain, CancellationToken cancellationToken = default)
        {
            var response = await QueryAsync(domain, QueryType.TXT, cancellationToken);
            if (response.Status != DnsStatus.Ok)
            {
                return (response.Status, Array.Empty<string>());
            }

            // A TXT record can be split into several strings; they are joined without separators (RFC 7208 3.3).
            var records = response.Answers!.TxtRecords().Select(r => string.Concat(r.Text)).ToList();
            return (DnsStatus.Ok, records);
        }

        public async Task<(DnsStatus Status, IReadOnlyList<MxHost> Records)> GetMxAsync(string domain, CancellationToken cancellationToken = default)
        {
            var response = await QueryAsync(domain, QueryType.MX, cancellationToken);
            if (response.Status != DnsStatus.Ok)
            {
                return (response.Status, Array.Empty<MxHost>());
            }

            var records = response.Answers!.MxRecords()
                .Select(r => new MxHost(r.Exchange.Value.TrimEnd('.'), r.Preference))
                .ToList();
            return (DnsStatus.Ok, records);
        }

        public async Task<(DnsStatus Status, IReadOnlyList<IPAddress> Records)> GetAddressesAsync(string host, CancellationToken cancellationToken = default)
        {
            if (IPAddress.TryParse(host, out var literal))
            {
                return (DnsStatus.Ok, new[] { literal });
            }

            var a = await QueryAsync(host, QueryType.A, cancellationToken);
            var aaaa = await QueryAsync(host, QueryType.AAAA, cancellationToken);
            var list = new List<IPAddress>();
            if (a.Answers != null) list.AddRange(a.Answers.ARecords().Select(r => r.Address));
            if (aaaa.Answers != null) list.AddRange(aaaa.Answers.AaaaRecords().Select(r => r.Address));

            if (list.Count > 0)
            {
                return (DnsStatus.Ok, list);
            }

            var status = a.Status == DnsStatus.TemporaryFailure || aaaa.Status == DnsStatus.TemporaryFailure
                ? DnsStatus.TemporaryFailure
                : DnsStatus.NotFound;
            return (status, Array.Empty<IPAddress>());
        }

        private async Task<(DnsStatus Status, IEnumerable<DnsResourceRecord>? Answers)> QueryAsync(string name, QueryType type, CancellationToken cancellationToken)
        {
            try
            {
                var result = await _lookup.QueryAsync(name, type, QueryClass.IN, cancellationToken);
                if (result.HasError)
                {
                    return result.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain
                        ? (DnsStatus.NotFound, null)
                        : (DnsStatus.TemporaryFailure, null);
                }

                return result.Answers.Count == 0 ? (DnsStatus.NotFound, result.Answers) : (DnsStatus.Ok, result.Answers);
            }
            catch (DnsResponseException)
            {
                return (DnsStatus.TemporaryFailure, null);
            }
        }
    }
}
