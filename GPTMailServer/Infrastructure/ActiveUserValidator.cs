using GPTMailServer.Data.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace GPTMailServer.Infrastructure
{
    /// <summary>
    /// Signs a user out when their mailbox, domain or client is switched off in Master Settings, or when their
    /// password has changed since they signed in. The answer is cached for a minute per user so normal browsing
    /// does not hit the database on every request.
    /// </summary>
    public static class ActiveUserValidator
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

        public static string CacheKey(long userId) => "active-user:" + userId;

        /// <summary>Drops the cached answer so the next request checks the database again.</summary>
        public static void Forget(IMemoryCache cache, long userId) => cache.Remove(CacheKey(userId));

        public static async Task ValidateAsync(CookieValidatePrincipalContext context)
        {
            var userId = context.Principal?.GetUserId() ?? 0;
            if (userId == 0)
            {
                return;
            }

            var cache = context.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
            var cacheKey = CacheKey(userId);

            // The cached value is the user's current session stamp, or an empty string when the user is not active.
            if (!cache.TryGetValue(cacheKey, out string? currentStamp) || currentStamp == null)
            {
                var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountRepository>();
                var user = await accounts.FindByIdAsync(userId, context.HttpContext.RequestAborted);
                currentStamp = user == null ? string.Empty : SessionStamp.For(user.passwordhash);
                cache.Set(cacheKey, currentStamp, CheckEvery);
            }

            // Cookies issued before stamps existed carry none; they stay valid until they expire.
            var cookieStamp = context.Principal?.FindFirst(SessionStamp.ClaimType)?.Value;
            var passwordChanged = cookieStamp != null && !string.Equals(cookieStamp, currentStamp, StringComparison.Ordinal);

            if (currentStamp.Length == 0 || passwordChanged)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }
    }
}
