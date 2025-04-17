using GPTMailServer.Models;
using GPTMailServer.Services.Account;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using static GPTMailServer.Models.ViewModel.AccountViewModel;
using System.Security.Claims;

namespace GPTMailServer.Controllers
{
    [Authorize]
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly AccountService _accService;

        public HomeController(
            ILogger<HomeController> logger,
            AccountService accService)
        {
            _logger = logger;
            _accService = accService;
        }


        [Authorize]
        public async Task<IActionResult> Index()
        {
            // Get user info from claims (more secure than session)
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            // Basic validation (though [Authorize] should handle most of this)
            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            // Set view data
            ViewData["UserName"] = userName;

            // Get user ID and inbox items
            var userId = await _accService.GetMailUserId(userEmail);

            if (userId <= 0)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            var inboxItems = await _accService.GetInbox(userId)
                ?? new List<InboxViewModel>();

            return View(inboxItems);
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    
    }
}
