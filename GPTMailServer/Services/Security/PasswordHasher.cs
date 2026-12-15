using System.Security.Cryptography;
using System.Text;

namespace GPTMailServer.Services.Security
{
    /// <summary>
    /// PBKDF2-SHA256 password hashing. Hashes are stored as "pbkdf2$iterations$salt$hash".
    /// Accounts created before this change store Base64(SHA256(password + salt)); those still verify
    /// and are flagged for an upgrade so the next successful login rewrites them in the new format.
    /// </summary>
    public static class PasswordHasher
    {
        private const string Prefix = "pbkdf2";

        /// <summary>Stored in the old Salt column for new-style hashes, whose salt is inside the hash itself.</summary>
        public const string ModernSaltMarker = "pbkdf2";

        /// <summary>A valid hash of a random value, used to spend equal time when the account does not exist.</summary>
        public static readonly string DummyHash = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));

        private const int Iterations = 210_000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        public static string Hash(string password)
        {
            ArgumentNullException.ThrowIfNull(password);
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public static PasswordVerification Verify(string password, string storedHash, string? legacySalt)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
            {
                return PasswordVerification.Failed;
            }

            if (storedHash.StartsWith(Prefix + "$", StringComparison.Ordinal))
            {
                var parts = storedHash.Split('$');
                if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations) || iterations <= 0)
                {
                    return PasswordVerification.Failed;
                }

                try
                {
                    var salt = Convert.FromBase64String(parts[2]);
                    var expected = Convert.FromBase64String(parts[3]);
                    var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
                    if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                    {
                        return PasswordVerification.Failed;
                    }

                    return iterations < Iterations ? PasswordVerification.SuccessRehashNeeded : PasswordVerification.Success;
                }
                catch (FormatException)
                {
                    return PasswordVerification.Failed;
                }
            }

            // Legacy format.
            var legacy = SHA256.HashData(Encoding.UTF8.GetBytes(password + (legacySalt ?? string.Empty)));
            byte[] stored;
            try
            {
                stored = Convert.FromBase64String(storedHash);
            }
            catch (FormatException)
            {
                return PasswordVerification.Failed;
            }

            return CryptographicOperations.FixedTimeEquals(legacy, stored)
                ? PasswordVerification.SuccessRehashNeeded
                : PasswordVerification.Failed;
        }
    }

    public enum PasswordVerification
    {
        Failed,
        Success,
        SuccessRehashNeeded
    }
}
