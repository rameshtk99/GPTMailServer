using System.Globalization;
using System.Security.Claims;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Mail;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Controllers
{
    [AllowAnonymous]
    public class AccountController : Controller
    {
        private readonly AccountService _accounts;
        private readonly LocalDomainService _domains;
        private readonly ILogger<AccountController> _logger;

        public AccountController(AccountService accounts, LocalDomainService domains, ILogger<AccountController> logger)
        {
            _accounts = accounts;
            _domains = domains;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimitPolicies.SignIn)]
        public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _accounts.SignInAsync(model.EmailAddress, model.Password, ct);
            if (user == null)
            {
                _logger.LogInformation("Failed sign-in attempt");
                ModelState.AddModelError(string.Empty, "Wrong email or password. Try again.");
                model.Password = string.Empty;
                return View(model);
            }

            await SignInCookieAsync(user, model.RememberMe);
            return Url.IsLocalUrl(model.ReturnUrl) ? LocalRedirect(model.ReturnUrl!) : RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public async Task<IActionResult> Register(CancellationToken ct)
        {
            var domains = (await _domains.GetDomainsAsync(ct)).OrderBy(d => d).ToList();
            return View(new RegisterViewModel { Domains = domains, Domain = domains.FirstOrDefault() ?? string.Empty });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimitPolicies.SignIn)]
        public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
        {
            model.Domains = (await _domains.GetDomainsAsync(ct)).OrderBy(d => d).ToList();
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var result = await _accounts.RegisterAsync(model, ct);
            if (!result.Success)
            {
                ModelState.AddModelError(string.Empty, result.Error ?? "Your account could not be created.");
                return View(model);
            }

            await SignInCookieAsync(result.User!, persistent: false);
            return RedirectToAction("Index", "Home");
        }

        /// <summary>Domains a new account can use (kept for the existing sign-up script).</summary>
        [HttpGet]
        public async Task<IActionResult> GetDomain(CancellationToken ct)
        {
            var domains = (await _domains.GetDomainsAsync(ct)).OrderBy(d => d).ToList();
            return Json(domains);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        public IActionResult AccessDenied() => RedirectToAction(nameof(Login));

        private async Task SignInCookieAsync(MailUser user, bool persistent)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.mailuserid.ToString(CultureInfo.InvariantCulture)),
                new(ClaimTypes.Name, user.fullname),
                new(ClaimTypes.Email, user.emailaddress)
            };

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties
                {
                    IsPersistent = persistent,
                    ExpiresUtc = persistent ? DateTimeOffset.UtcNow.AddDays(14) : null,
                    AllowRefresh = true
                });
        }
    }

    public static class RateLimitPolicies
    {
        public const string SignIn = "sign-in";
        public const string Api = "mail-api";
    }
}
