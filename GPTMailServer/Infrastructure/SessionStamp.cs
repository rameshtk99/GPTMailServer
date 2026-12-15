using System.Security.Cryptography;
using System.Text;

namespace GPTMailServer.Infrastructure
{
    /// <summary>
    /// A short fingerprint of the stored password hash, kept in the sign-in cookie. When the password changes
    /// (for example an admin reset), the fingerprint no longer matches and the old cookie stops working.
    /// </summary>
    public static class SessionStamp
    {
        public const string ClaimType = "gpm:stamp";

        public static string For(string passwordHash)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? string.Empty));
            return Convert.ToHexString(hash, 0, 8);
        }
    }
}
