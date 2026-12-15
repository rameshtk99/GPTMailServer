using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Services.Mail
{
    /// <summary>The domains this server is the mail server for: SMTP:Domain plus the active rows of DomainList.</summary>
    public class LocalDomainService
    {
        private const string CacheKey = "local-mail-domains";
        private readonly AccountRepository _accounts;
        private readonly IMemoryCache _cache;
        private readonly SmtpOptions _smtp;

        public LocalDomainService(AccountRepository accounts, IMemoryCache cache, IOptions<SmtpOptions> smtp)
        {
            _accounts = accounts;
            _cache = cache;
            _smtp = smtp.Value;
        }

        public async Task<IReadOnlyCollection<string>> GetDomainsAsync(CancellationToken ct = default)
        {
            if (_cache.TryGetValue(CacheKey, out HashSet<string>? cached) && cached != null)
            {
                return cached;
            }

            var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(_smtp.Domain))
            {
                domains.Add(_smtp.Domain.Trim());
            }

            foreach (var domain in await _accounts.GetActiveDomainsAsync(ct))
            {
                if (!string.IsNullOrWhiteSpace(domain))
                {
                    domains.Add(domain.Trim());
                }
            }

            _cache.Set(CacheKey, domains, TimeSpan.FromMinutes(1));
            return domains;
        }

        public async Task<bool> IsLocalAsync(string domain, CancellationToken ct = default)
        {
            var domains = await GetDomainsAsync(ct);
            return domains.Contains(domain.Trim().TrimEnd('.'));
        }

        public static string DomainOf(string address)
        {
            var at = address.LastIndexOf('@');
            return at < 0 ? string.Empty : address[(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant();
        }
    }
}
