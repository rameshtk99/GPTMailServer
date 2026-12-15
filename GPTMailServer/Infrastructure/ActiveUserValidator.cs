using GPTMailServer.Data.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace GPTMailServer.Infrastructure
{
    /// <summary>
    /// Signs a user out when their mailbox, domain or client is switched off in Master Settings.
    /// The answer is cached for a minute per user so normal browsing does not hit the database on every request.
    /// </summary>
    public static class ActiveUserValidator
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

        public static async Task ValidateAsync(CookieValidatePrincipalContext context)
        {
            var userId = context.Principal?.GetUserId() ?? 0;
            if (userId == 0)
            {
                return;
            }

            var cache = context.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
            var cacheKey = "active-user:" + userId;
            if (!cache.TryGetValue(cacheKey, out bool active))
            {
                var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountRepository>();
                active = await accounts.FindByIdAsync(userId, context.HttpContext.RequestAborted) != null;
                cache.Set(cacheKey, active, CheckEvery);
            }

            if (!active)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }
    }
}
