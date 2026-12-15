using System.Collections.Concurrent;
using GPTMailServer.Data;
using GPTMailServer.Options;
using GPTMailServer.Services.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Cryptography;

namespace GPTMailServer.Services.Mail
{
    /// <summary>
    /// Adds a DKIM-Signature to outgoing mail when SMTP:DKIMEnabled is true and the sender's domain has a key.
    /// A key saved in Master Settings (encrypted in the database) wins; otherwise the key file from configuration is used.
    /// </summary>
    public sealed class DkimSigningService
    {
        private static readonly HeaderId[] SignedHeaders =
        {
            HeaderId.From, HeaderId.Sender, HeaderId.ReplyTo, HeaderId.To, HeaderId.Cc, HeaderId.Subject,
            HeaderId.Date, HeaderId.MessageId, HeaderId.InReplyTo, HeaderId.References,
            HeaderId.MimeVersion, HeaderId.ContentType, HeaderId.ContentTransferEncoding
        };

        /// <summary>How long a loaded key is reused before the database is read again (covers changes made by another server).</summary>
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

        private readonly SmtpOptions _options;
        private readonly ILogger<DkimSigningService> _logger;
        private readonly IServiceScopeFactory? _scopes;
        private readonly DkimKeyService? _keys;
        private readonly ConcurrentDictionary<string, (Lazy<DkimSigner?> Signer, DateTime LoadedAt)> _signers = new(StringComparer.OrdinalIgnoreCase);

        public DkimSigningService(
            IOptions<SmtpOptions> options,
            ILogger<DkimSigningService> logger,
            IServiceScopeFactory? scopes = null,
            DkimKeyService? keys = null)
        {
            _options = options.Value;
            _logger = logger;
            _scopes = scopes;
            _keys = keys;
        }

        /// <summary>Forgets the cached key of a domain after it was changed in Master Settings.</summary>
        public void Invalidate(string domain) => _signers.TryRemove(Normalize(domain), out _);

        /// <summary>True when mail from the main domain is signed.</summary>
        public bool IsEnabled => SignerFor(_options.Domain) != null;

        /// <summary>
        /// Signs the message in place with the key of its From domain, so each hosted domain passes DKIM and DMARC
        /// on its own. The message must already be prepared for 7-bit transport.
        /// </summary>
        public void Sign(MimeMessage message)
        {
            var domain = LocalDomainService.DomainOf(message.From.Mailboxes.FirstOrDefault()?.Address ?? string.Empty);
            var signer = domain.Length == 0 ? null : SignerFor(domain);
            if (signer == null)
            {
                return;
            }

            try
            {
                var headers = SignedHeaders.Where(h => message.Headers.Contains(h)).ToArray();
                signer.Sign(message, headers);
            }
            catch (Exception ex)
            {
                // A message without a signature still gets delivered; most receivers only mark it as unsigned.
                _logger.LogError(ex, "DKIM signing failed for {Domain}; the message is sent unsigned.", domain);
            }
        }

        private DkimSigner? SignerFor(string domain)
        {
            if (!_options.DKIMEnabled || string.IsNullOrWhiteSpace(domain))
            {
                return null;
            }

            var key = Normalize(domain);
            var now = DateTime.UtcNow;
            var entry = _signers.AddOrUpdate(
                key,
                d => (NewLazy(d), now),
                (d, existing) => now - existing.LoadedAt > CacheLifetime ? (NewLazy(d), now) : existing);
            return entry.Signer.Value;
        }

        private static string Normalize(string domain) => domain.Trim().TrimEnd('.').ToLowerInvariant();

        private Lazy<DkimSigner?> NewLazy(string domain) =>
            new(() => CreateSignerFromDatabase(domain) ?? CreateSigner(domain), LazyThreadSafetyMode.ExecutionAndPublication);

        private DkimSigner? CreateSignerFromDatabase(string domain)
        {
            if (_scopes == null || _keys == null)
            {
                return null;
            }

            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<MailDbContext>();
                var row = db.DomainLists.AsNoTracking()
                    .Where(d => d.DomainName == domain && d.DkimPrivateKeyProtected != null)
                    .Select(d => new { d.DkimSelector, d.DkimPrivateKeyProtected })
                    .FirstOrDefault();
                if (row == null)
                {
                    return null;
                }

                var pem = _keys.Unprotect(row.DkimPrivateKeyProtected!);
                using var stream = new MemoryStream(DkimKeyService.PemBytes(pem));
                return NewSigner(stream, domain, string.IsNullOrWhiteSpace(row.DkimSelector) ? _options.Selector : row.DkimSelector);
            }
            catch (Exception ex)
            {
                // Typically the Data Protection key ring was lost or changed; generating a new key in Master Settings fixes it.
                _logger.LogError(ex, "The DKIM key saved for {Domain} could not be read. Its mail is sent unsigned.", domain);
                return null;
            }
        }

        private static DkimSigner NewSigner(Stream key, string domain, string selector) =>
            new(key, domain, selector, DkimSignatureAlgorithm.RsaSha256)
            {
                HeaderCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                BodyCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                AgentOrUserIdentifier = "@" + domain
            };

        private DkimSigner? CreateSigner(string domain)
        {
            string? path;
            if (string.Equals(domain, _options.Domain.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
            {
                path = _options.PrivateKeyLocation;
            }
            else if (!_options.DkimKeys.TryGetValue(domain, out path))
            {
                _logger.LogInformation("No DKIM key is set for {Domain} (Master Settings or SMTP:DkimKeys). Its mail is sent unsigned.", domain);
                return null;
            }

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                _logger.LogWarning("The DKIM key file for {Domain} was not found. Its mail is sent unsigned.", domain);
                return null;
            }

            try
            {
                using var stream = File.OpenRead(path);
                return NewSigner(stream, domain, _options.Selector);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The DKIM key for {Domain} could not be loaded. Its mail is sent unsigned.", domain);
                return null;
            }
        }
    }
}
