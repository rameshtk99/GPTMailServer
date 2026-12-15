using GPTMailServer.Options;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Cryptography;

namespace GPTMailServer.Services.Mail
{
    /// <summary>Adds a DKIM-Signature to outgoing mail when SMTP:DKIMEnabled is true and the key file can be read.</summary>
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
        private readonly Lazy<DkimSigner?> _signer;

        public DkimSigningService(IOptions<SmtpOptions> options, ILogger<DkimSigningService> logger)
        {
            _options = options.Value;
            _logger = logger;
            _signer = new Lazy<DkimSigner?>(CreateSigner, LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public bool IsEnabled => _signer.Value != null;

        /// <summary>Signs the message in place. The message must already be prepared for 7-bit transport.</summary>
        public void Sign(MimeMessage message)
        {
            var signer = _signer.Value;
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
                _logger.LogError(ex, "DKIM signing failed; the message is sent unsigned.");
            }
        }

        private DkimSigner? CreateSigner()
        {
            if (!_options.DKIMEnabled)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(_options.PrivateKeyLocation) || !File.Exists(_options.PrivateKeyLocation))
            {
                _logger.LogWarning("DKIM is enabled but the private key file was not found (SMTP:PrivateKeyLocation). Mail is sent unsigned.");
                return null;
            }

            try
            {
                return new DkimSigner(_options.PrivateKeyLocation, _options.Domain, _options.Selector, DkimSignatureAlgorithm.RsaSha256)
                {
                    HeaderCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                    BodyCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                    AgentOrUserIdentifier = "@" + _options.Domain
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The DKIM private key could not be loaded. Mail is sent unsigned.");
                return null;
            }
        }
    }
}
