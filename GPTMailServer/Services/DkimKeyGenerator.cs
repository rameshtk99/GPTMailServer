using System;
using System.IO;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace GPTMailServer.Services
{
    public class DkimKeyGenerator
    {
        public static void GenerateDkimKeys(string privateKeyPath, string publicKeyPath, int keySize = 2048)
        {
            // Generate an RSA key pair
            var keyPairGenerator = new RsaKeyPairGenerator();
            keyPairGenerator.Init(new KeyGenerationParameters(new SecureRandom(), keySize));
            AsymmetricCipherKeyPair keyPair = keyPairGenerator.GenerateKeyPair();

            // Save the private key to a file in PEM format
            using (var writer = new StreamWriter(privateKeyPath))
            {
                var pemWriter = new PemWriter(writer);
                pemWriter.WriteObject(keyPair.Private);
            }

            // Save the public key to a file in PEM format
            using (var writer = new StreamWriter(publicKeyPath))
            {
                var pemWriter = new PemWriter(writer);
                pemWriter.WriteObject(keyPair.Public);
            }

            Console.WriteLine("DKIM keys generated successfully:");
            Console.WriteLine($"Private Key: {privateKeyPath}");
            Console.WriteLine($"Public Key: {publicKeyPath}");
        }
    }
}
