using System.Globalization;
using System.Security.Claims;

namespace GPTMailServer.Infrastructure
{
    public static class ClaimsPrincipalExtensions
    {
        /// <summary>The signed-in user's MailUserId, taken from the authentication cookie (never from the request).</summary>
        public static long GetUserId(this ClaimsPrincipal user)
        {
            var value = user.FindFirstValue(ClaimTypes.NameIdentifier);
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;
        }

        public static string GetEmail(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

        public static string GetDisplayName(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Name) ?? user.GetEmail();
    }
}
