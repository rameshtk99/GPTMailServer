using GPTMailServer.Data.Repositories;
using Microsoft.Extensions.Caching.Memory;

namespace GPTMailServer.Services.Mail
{
    /// <summary>
    /// The domains this server is the mail server for: the active rows of domainlist. SMTP:Domain and
    /// SMTP:AdditionalDomains are added to that table at startup (see DatabaseMigrationExtensions).
    /// </summary>
    public class LocalDomainService
    {
        private const string CacheKey = "local-mail-domains";
        private readonly AccountRepository _accounts;
        private readonly IMemoryCache _cache;

        public LocalDomainService(AccountRepository accounts, IMemoryCache cache)
        {
            _accounts = accounts;
            _cache = cache;
        }

        public async Task<IReadOnlyCollection<string>> GetDomainsAsync(CancellationToken ct = default)
        {
            if (_cache.TryGetValue(CacheKey, out HashSet<string>? cached) && cached != null)
            {
                return cached;
            }

            var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

        /// <summary>Forgets the cached list, for example after a domain is added.</summary>
        public void Invalidate() => _cache.Remove(CacheKey);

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
