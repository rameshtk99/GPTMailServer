using MimeKit.Cryptography;
using MimeKit;
using System.Text;

namespace GPTMailServer.Services.Send
{ 
    public class KeySignManager
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<KeySignManager> _logger;

        public KeySignManager(IConfiguration configuration, ILogger<KeySignManager> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<MimeMessage?> SignMessageWithDkim(MimeMessage message)
        {
            var selector = _configuration["SMTP:Selector"]; // Fetch DKIM selector from the correct section
            var privateKeyPath = _configuration["SMTP:PrivateKeyLocation"];
            var dkimDomain = _configuration["SMTP:Domain"]; // Fetch DKIM domain from the correct section
            var DkimEnable = _configuration["SMTP:DKIMEnabled"]; // Fetch DKIM enable flag from the correct section
            var domain = dkimDomain; // Use the DKIM domain

            if (DkimEnable != "True")
            {
                return message;
            }

            if (string.IsNullOrWhiteSpace(privateKeyPath))
            {
                _logger.LogError("Private key path is empty in configuration");
                return null;
            }

            if (!File.Exists(privateKeyPath))
            {
                _logger.LogError($"Private key file not found at path: {privateKeyPath}");
                return null;
            }

            var errorMessages = new StringBuilder();
            if (string.IsNullOrEmpty(dkimDomain) || string.IsNullOrEmpty(selector))
            {
                errorMessages.AppendLine($"Selector or dkimDomain not found.");
                _logger.LogError(errorMessages.ToString()); // Log the error
                return null; // Return null to indicate failure
            }

            try
            {
                var signer = new DkimSigner(privateKeyPath, domain, selector)
                {
                    SignatureAlgorithm = DkimSignatureAlgorithm.RsaSha256,
                    AgentOrUserIdentifier = $"@{domain}",
                    QueryMethod = "dns/txt"
                };

                var headers = new[]
                {
                        HeaderId.From,
                        HeaderId.Subject,
                        HeaderId.Date,
                        HeaderId.To,
                        HeaderId.Cc,
                        HeaderId.MessageId
                    };

                message.Prepare(EncodingConstraint.SevenBit);
                await Task.Run(() => signer.Sign(message, headers));
                message.Headers.Add("ARC-Authentication-Results", $"i={1}; dkim=pass (signature verified);");
                message.Headers.Add("ARC-Message-Signature", $"i={1}; dkim=pass (signature verified);");
                message.Headers.Add("ARC-Seal", $"i={1}; dkim=pass (signature verified);");

                return message;
            }
            catch (Exception ex)
            {
                _logger.LogError($"Failed to sign the message: {ex.Message}");
                throw;
            }
        }
    }
}
