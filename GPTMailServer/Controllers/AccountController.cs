using System.Globalization;
using System.Security.Claims;
using GPTMailServer.Infrastructure;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Account;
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
        private readonly Data.Repositories.AccountRepository _accountRepo;
        private readonly ILogger<AccountController> _logger;

        public AccountController(AccountService accounts, Data.Repositories.AccountRepository accountRepo, ILogger<AccountController> logger)
        {
            _accounts = accounts;
            _accountRepo = accountRepo;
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
            var domains = await _accountRepo.GetSignUpDomainsAsync(ct);
            return View(new RegisterViewModel { Domains = domains, Domain = domains.FirstOrDefault() ?? string.Empty });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(RateLimitPolicies.SignIn)]
        public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
        {
            model.Domains = await _accountRepo.GetSignUpDomainsAsync(ct);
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
            return Json(await _accountRepo.GetSignUpDomainsAsync(ct));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }

        /// <summary>Shown when a signed-in user opens a page they may not use, such as Master Settings.</summary>
        [HttpGet]
        public IActionResult AccessDenied()
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return RedirectToAction(nameof(Login));
            }

            Response.StatusCode = StatusCodes.Status403Forbidden;
            return View();
        }

        private async Task SignInCookieAsync(MailUser user, bool persistent)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.mailuserid.ToString(CultureInfo.InvariantCulture)),
                new(ClaimTypes.Name, user.fullname),
                new(ClaimTypes.Email, user.emailaddress),
                new(SessionStamp.ClaimType, SessionStamp.For(user.passwordhash))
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
