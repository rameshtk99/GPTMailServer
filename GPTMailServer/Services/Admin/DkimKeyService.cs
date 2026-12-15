using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace GPTMailServer.Services.Admin
{
    /// <summary>A new DKIM key pair: the encrypted private key for the database and the public key for DNS.</summary>
    public sealed record DkimKeyPair(string ProtectedPrivateKey, string PublicKey);

    /// <summary>
    /// Creates DKIM keys and encrypts or decrypts the private key with ASP.NET Core Data Protection,
    /// so the database alone never holds a usable key.
    /// </summary>
    public sealed class DkimKeyService
    {
        private const string Purpose = "GPTMailServer.DkimPrivateKey.v1";
        public const int KeySizeBits = 2048;

        private readonly IDataProtector _protector;

        public DkimKeyService(IDataProtectionProvider provider)
        {
            _protector = provider.CreateProtector(Purpose);
        }

        public DkimKeyPair Generate()
        {
            using var rsa = RSA.Create(KeySizeBits);
            var privatePem = rsa.ExportRSAPrivateKeyPem();
            var publicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
            return new DkimKeyPair(Protect(privatePem), publicKey);
        }

        /// <summary>Checks a PEM key the admin pasted in and returns it encrypted with its public key, or an error.</summary>
        public bool TryImport(string pem, out DkimKeyPair? pair, out string error)
        {
            pair = null;
            error = string.Empty;
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(pem);
                if (rsa.KeySize < 1024)
                {
                    error = "The key is too short. Use an RSA key of 1024 bits or more (2048 is recommended).";
                    return false;
                }

                // Store the key in one standard form, whatever the admin pasted.
                pair = new DkimKeyPair(Protect(rsa.ExportRSAPrivateKeyPem()), Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or CryptographicException)
            {
                error = "That is not an RSA private key in PEM form (-----BEGIN PRIVATE KEY----- or -----BEGIN RSA PRIVATE KEY-----).";
                return false;
            }
        }

        public string Unprotect(string protectedPrivateKey) => _protector.Unprotect(protectedPrivateKey);

        private string Protect(string privatePem) => _protector.Protect(privatePem);

        /// <summary>The TXT record value to publish at {selector}._domainkey.{domain}.</summary>
        public static string DnsRecordValue(string publicKey) => $"v=DKIM1; k=rsa; p={publicKey}";

        public static byte[] PemBytes(string pem) => Encoding.ASCII.GetBytes(pem);
    }
}
