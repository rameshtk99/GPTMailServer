using GPTMailServer.Models;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Account;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using PhoneNumbers;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;

namespace GPTMailServer.Controllers
{
    public class AccountController : Controller
    {
        private readonly AccountService _accService;
        public AccountController(AccountService accService)
        {
            _accService = accService;
        }

        // Dummy DB (replace with real database query)
        private static List<MailDbModel.MailUser> _users = new();

        // TODO: Remove this after you add DB
        //public AccountController()
        //{
        //    // Pre-registered sample user (hashed password)
        //    if (!_users.Any())
        //    {
        //        var salt = Guid.NewGuid().ToString();
        //        var passwordHash = HashPassword("test12345", salt);

        //        _users.Add(new MailDbModel.MailUser
        //        {
        //            MailUserId = 1,
        //            FullName = "Demo User",
        //            EmailAddress = "demo@mail.com",
        //            Salt = salt,
        //            PasswordHash = passwordHash
        //        });
        //    }
        //}

        [HttpGet]
        public IActionResult Login()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Login(AccountViewModel.User model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var result = await _accService.Login(model);

            if (!result.IsSuccess)
            {
                ModelState.AddModelError("ErrorMessage", result.Message ?? "Invalid login attempt");
                return View(model);
            }

            if (result.IsSuccess && result.Data != null)
            {
                dynamic data = result.Data;
                List<string> myList = ((IEnumerable<object>)data).Select(x => x?.ToString() ?? string.Empty).ToList();
                string nameProp = string.Join(", ", myList);
                string extractedName = nameProp.Split('=')[1].TrimEnd('}');
                string username = extractedName.Trim();


                // Store in session
                HttpContext.Session.SetString("UserEmail", model.EmailAddress);
                HttpContext.Session.SetString("UserName", username);

                // Create claims identity
                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.Name, username),
                    new Claim(ClaimTypes.Email, model.EmailAddress)
                };

                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(claimsIdentity));
            }

            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Register(AccountViewModel.RegisterViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var emailDomain = await _accService.getDomain();

            // Validate Email Address format
            if (!new EmailAddressAttribute().IsValid(model.EmailAddress))
            {
                ModelState.AddModelError("EmailAddress", "Invalid email address format.");
                return View(model);
            }

            // Check if email ends with the configured domain
            if (!model.EmailAddress.EndsWith($"@{emailDomain}", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError("EmailAddress", $"Email must be from {emailDomain} domain.");
                return View(model);
            }

            // Verify password match
            if (model.PasswordHash != model.ConfirmPassword)
            {
                ModelState.AddModelError("ConfirmPassword", "Passwords do not match.");
                return View(model);
            }

            // Validate password strength
            if (model.PasswordHash.Length < 8)
            {
                ModelState.AddModelError("PasswordHash", "Password must be at least 8 characters long.");
                return View(model);
            }

            // Validate Mobile Number
            try
            {
                var phoneNumberUtil = PhoneNumberUtil.GetInstance();
                var countryCode = "NP";
                var phoneNumber = phoneNumberUtil.Parse(model.MobileNo.ToString(), countryCode);

                if (!phoneNumberUtil.IsValidNumber(phoneNumber))
                {
                    ModelState.AddModelError("MobileNo", "Invalid mobile number.");
                    return View(model);
                }
            }
            catch (NumberParseException)
            {
                ModelState.AddModelError("MobileNo", "Invalid mobile number format.");
                return View(model);
            }

            // Attempt to create user
            var result = await _accService.CreateMailUser(model);

            if (!result.IsSuccess)
            {
                var errorMessage = result.Message ?? "Registration failed. Please try again.";

                if (errorMessage.Contains("email", StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError("EmailAddress", errorMessage);
                }
                else if (errorMessage.Contains("mobile", StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError("MobileNo", errorMessage);
                }
                else
                {
                    ModelState.AddModelError(string.Empty, errorMessage);
                }

                return View(model);
            }

            // Registration successful - set session values
            HttpContext.Session.SetString("UserEmail", model.EmailAddress);
            HttpContext.Session.SetString("UserName", model.FullName);

            // Create and set authentication cookie (like login method)
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, model.FullName),
                new Claim(ClaimTypes.Email, model.EmailAddress),
                // Add additional claims as needed (e.g., roles)
            };

            var authProperties = new AuthenticationProperties
            {
                IsPersistent = false, // Set to true for "remember me" functionality
                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(15) // Session timeout
            };

            var claimsIdentity = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(claimsIdentity),
                authProperties);

            // Add success message
            TempData["RegistrationSuccess"] = true;

            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public async Task<IActionResult> getdomain()
        {
            var domain = await _accService.getDomain();
            return Json(new { domain });
            //return View(domain);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            // Clear the current session
            HttpContext.Session.Clear();

            // Sign out of the authentication scheme
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            // Clear any existing identity
            HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

            return RedirectToAction("Login", "Account");
        }
       
        public async Task<IActionResult> Inbox()
        {
            // HttpContext.Session.SetString("UserEmail", model.EmailAddress);
            var useremail = HttpContext.Session.GetString("UserEmail");
            if (useremail == null)
            {
                return RedirectToAction("Login");
            }
            var userid = await _accService.GetMailUserId(useremail);
            if (userid == 0 )
            {
                return RedirectToAction("Login");
            }

            var inboxItems = await _accService.GetInbox(userid);

            return View(inboxItems);
        }

    }
}