using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using GPTMailServer.Options;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Services.Security
{
    /// <summary>
    /// Checks HTTP Basic credentials for the /api/mail endpoints against the MailApi settings.
    /// With no credentials configured, every call is refused.
    /// </summary>
    public class ApiCredentialValidator
    {
        private readonly IOptionsMonitor<MailApiOptions> _options;

        public ApiCredentialValidator(IOptionsMonitor<MailApiOptions> options)
        {
            _options = options;
        }

        public bool IsConfigured
        {
            get
            {
                var o = _options.CurrentValue;
                return !string.IsNullOrEmpty(o.Username) && !string.IsNullOrEmpty(o.Password);
            }
        }

        public bool IsAuthorized(string? authorizationHeader)
        {
            if (!IsConfigured || string.IsNullOrWhiteSpace(authorizationHeader))
            {
                return false;
            }

            if (!AuthenticationHeaderValue.TryParse(authorizationHeader, out var header)
                || !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(header.Parameter))
            {
                return false;
            }

            string decoded;
            try
            {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter));
            }
            catch (FormatException)
            {
                return false;
            }

            var separator = decoded.IndexOf(':');
            if (separator <= 0)
            {
                return false;
            }

            var o = _options.CurrentValue;
            var userOk = FixedTimeEquals(decoded[..separator], o.Username!);
            var passOk = FixedTimeEquals(decoded[(separator + 1)..], o.Password!);
            return userOk & passOk;
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            var ha = SHA256.HashData(Encoding.UTF8.GetBytes(a));
            var hb = SHA256.HashData(Encoding.UTF8.GetBytes(b));
            return CryptographicOperations.FixedTimeEquals(ha, hb);
        }
    }
}
