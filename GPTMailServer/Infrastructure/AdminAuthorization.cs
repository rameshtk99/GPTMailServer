using GPTMailServer.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Infrastructure
{
    public static class AdminPolicies
    {
        /// <summary>Only addresses listed in Admin:Emails may open Master Settings.</summary>
        public const string MasterAdmin = "MasterAdmin";
    }

    public sealed class MasterAdminRequirement : IAuthorizationRequirement
    {
    }

    /// <summary>
    /// Checks the signed-in address against Admin:Emails on every request, so an admin who is removed from
    /// the list loses access at once, without waiting for the sign-in cookie to expire.
    /// </summary>
    public sealed class MasterAdminHandler : AuthorizationHandler<MasterAdminRequirement>
    {
        private readonly IOptionsMonitor<AdminOptions> _options;

        public MasterAdminHandler(IOptionsMonitor<AdminOptions> options)
        {
            _options = options;
        }

        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MasterAdminRequirement requirement)
        {
            if (context.User.Identity?.IsAuthenticated == true && _options.CurrentValue.IsAdmin(context.User.GetEmail()))
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }
}
