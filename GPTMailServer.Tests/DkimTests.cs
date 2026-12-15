using System.Security.Cryptography;
using GPTMailServer.Options;
using GPTMailServer.Services.Mail;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using MimeKit.Cryptography;
using Xunit;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace GPTMailServer.Tests
{
    public sealed class DkimTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "gptmail-dkim-" + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<string, string> _publicKeys = new(StringComparer.OrdinalIgnoreCase);

        public DkimTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private string NewKey(string domain)
        {
            using var rsa = RSA.Create(2048);
            var path = Path.Combine(_dir, domain + ".pem");
            File.WriteAllText(path, rsa.ExportRSAPrivateKeyPem());
            _publicKeys[domain] = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
            return path;
        }

        private static MimeMessage Message(string from)
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(from));
            message.To.Add(MailboxAddress.Parse("someone@example.org"));
            message.Subject = "DKIM";
            message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId("test.local");
            message.Date = DateTimeOffset.UtcNow;
            message.Body = new TextPart("plain") { Text = "signed body" };
            message.Prepare(EncodingConstraint.SevenBit);
            return message;
        }

        [Fact]
        public void EachHostedDomainIsSignedWithItsOwnKey()
        {
            var options = new SmtpOptions
            {
                Domain = "main.example",
                DKIMEnabled = true,
                Selector = "mail",
                PrivateKeyLocation = NewKey("main.example"),
                DkimKeys = { ["second.example"] = NewKey("second.example") }
            };
            var service = new DkimSigningService(MsOptions.Create(options), NullLogger<DkimSigningService>.Instance);

            foreach (var domain in new[] { "main.example", "second.example" })
            {
                var message = Message("user@" + domain);
                service.Sign(message);
                var header = message.Headers[message.Headers.IndexOf(HeaderId.DkimSignature)];
                Assert.Contains("d=" + domain, header.Value);
                var verifier = new DkimVerifier(new KeyLocator(_publicKeys));
                var result = verifier.Verify(message, header);
                Assert.True(result.Status == DkimSignatureStatus.Pass, "signature for " + domain + ": " + result.Status + " " + result.Reason);
            }

            var unsigned = Message("user@third.example");
            service.Sign(unsigned);
            Assert.False(unsigned.Headers.Contains(HeaderId.DkimSignature));
        }

        /// <summary>Answers the selector._domainkey TXT lookups from the keys made in this test, with no real DNS.</summary>
        private sealed class KeyLocator : IDnsResolver
        {
            private readonly Dictionary<string, string> _keys;

            public KeyLocator(Dictionary<string, string> keys) => _keys = keys;

            public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken = default)
            {
                var marker = "._domainkey.";
                var at = domain.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                var owner = at < 0 ? domain : domain[(at + marker.Length)..].TrimEnd('.');
                return _keys.TryGetValue(owner, out var key)
                    ? new DnsTxtResponse(new[] { "v=DKIM1; k=rsa; p=" + key })
                    : new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);
            }

            public Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken = default)
                => Task.FromResult(QueryTxt(domain, cancellationToken));
        }
    }
}
