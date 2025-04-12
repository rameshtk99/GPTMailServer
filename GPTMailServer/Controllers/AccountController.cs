using GPTMailServer.Models;
using GPTMailServer.Models.ViewModel;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using System.Text;

namespace GPTMailServer.Controllers
{
    public class AccountController : Controller
    {
        // Dummy DB (replace with real database query)
        private static List<MailDbModel.MailUser> _users = new();

        // TODO: Remove this after you add DB
        public AccountController()
        {
            // Pre-registered sample user (hashed password)
            if (!_users.Any())
            {
                var salt = Guid.NewGuid().ToString();
                var passwordHash = HashPassword("test12345", salt);

                _users.Add(new MailDbModel.MailUser
                {
                    MailUserId = 1,
                    FullName = "Demo User",
                    EmailAddress = "demo@mail.com",
                    Salt = salt,
                    PasswordHash = passwordHash
                });
            }
        }

        [HttpGet]
        public IActionResult Login()
        {
            return View();
        }

        [HttpPost]
        public IActionResult Login(AccountViewModel.User model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var user = _users.FirstOrDefault(u => u.EmailAddress == model.EmailAddress);
            if (user == null)
            {
                ModelState.AddModelError("", "Invalid email or password.");
                return View(model);
            }

            var hashed = HashPassword(model.Password, user.Salt);
            if (user.PasswordHash != hashed)
            {
                ModelState.AddModelError("", "Invalid email or password.");
                return View(model);
            }

            // Store user session
            HttpContext.Session.SetString("UserEmail", user.EmailAddress);
            HttpContext.Session.SetString("UserName", user.FullName);

            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        public IActionResult Register(AccountViewModel.RegisterViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            // Check if email already exists
            if (_users.Any(u => u.EmailAddress == model.EmailAddress))
            {
                ModelState.AddModelError("EmailAddress", "Email address is already registered.");
                return View(model);
            }

            // Verify password match
            if (model.Password != model.ConfirmPassword)
            {
                ModelState.AddModelError("ConfirmPassword", "Passwords do not match.");
                return View(model);
            }

            // Create new user
            var salt = Guid.NewGuid().ToString();
            var passwordHash = HashPassword(model.Password, salt);

            var newUser = new MailDbModel.MailUser
            {
                MailUserId = _users.Count + 1,
                FullName = model.Name,
                EmailAddress = model.EmailAddress,
                Salt = salt,
                PasswordHash = passwordHash
            };

            _users.Add(newUser);

            // Auto-login after registration
            HttpContext.Session.SetString("UserEmail", newUser.EmailAddress);
            HttpContext.Session.SetString("UserName", newUser.FullName);

            return RedirectToAction("Index", "Home");
        }

        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return RedirectToAction("Login");
        }

        private static string HashPassword(string password, string salt)
        {
            using var sha256 = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes(password + salt);
            var hash = sha256.ComputeHash(bytes);
            return Convert.ToBase64String(hash);
        }
    }
}