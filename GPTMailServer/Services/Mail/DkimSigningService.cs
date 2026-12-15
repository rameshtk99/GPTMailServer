using GPTMailServer.Options;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Cryptography;

namespace GPTMailServer.Services.Mail
{
    /// <summary>Adds a DKIM-Signature to outgoing mail when SMTP:DKIMEnabled is true and the sender's domain has a readable key.</summary>
    public sealed class DkimSigningService
    {
        private static readonly HeaderId[] SignedHeaders =
        {
            HeaderId.From, HeaderId.Sender, HeaderId.ReplyTo, HeaderId.To, HeaderId.Cc, HeaderId.Subject,
            HeaderId.Date, HeaderId.MessageId, HeaderId.InReplyTo, HeaderId.References,
            HeaderId.MimeVersion, HeaderId.ContentType, HeaderId.ContentTransferEncoding
        };

        private readonly SmtpOptions _options;
        private readonly ILogger<DkimSigningService> _logger;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<DkimSigner?>> _signers = new(StringComparer.OrdinalIgnoreCase);

        public DkimSigningService(IOptions<SmtpOptions> options, ILogger<DkimSigningService> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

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

            var key = domain.Trim().TrimEnd('.').ToLowerInvariant();
            return _signers.GetOrAdd(key, d => new Lazy<DkimSigner?>(() => CreateSigner(d), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        }

        private DkimSigner? CreateSigner(string domain)
        {
            string? path;
            if (string.Equals(domain, _options.Domain.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase))
            {
                path = _options.PrivateKeyLocation;
            }
            else if (!_options.DkimKeys.TryGetValue(domain, out path))
            {
                _logger.LogInformation("No DKIM key is set for {Domain} (SMTP:DkimKeys). Its mail is sent unsigned.", domain);
                return null;
            }

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                _logger.LogWarning("The DKIM key file for {Domain} was not found. Its mail is sent unsigned.", domain);
                return null;
            }

            try
            {
                return new DkimSigner(path, domain, _options.Selector, DkimSignatureAlgorithm.RsaSha256)
                {
                    HeaderCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                    BodyCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                    AgentOrUserIdentifier = "@" + domain
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The DKIM key for {Domain} could not be loaded. Its mail is sent unsigned.", domain);
                return null;
            }
        }
    }
}
