using System.Security.Cryptography;
using System.Text;

namespace GPTMailServer.Services
{
    public class Encryption
    {
        public string HashPassword(string password, string salt)
        {
            using var sha256 = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes(password + salt);
            var hash = sha256.ComputeHash(bytes);
            return Convert.ToBase64String(hash);
        }
    }
}
