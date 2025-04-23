using GPTMailServer.Models;
using GPTMailServer.Services.Account;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Security.Claims;
using static GPTMailServer.Models.ViewModel.AccountViewModel;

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
            ViewBag.UnreadCount = await _accService.GetUnreadEmailCount(userId);
            return View(inboxItems);
        }

        // Read Email
        [Authorize]
        public async Task<IActionResult> EmailDetail(string MessageId)
        {
            if (MessageId == null)
            {
                return RedirectToAction("Index", "Home");
            }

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
            
            
            var userId = await _accService.GetMailUserId(userEmail);
            ViewBag.UnreadCount = await _accService.GetUnreadEmailCount(userId);


            // Get email from your data source
            var email = await _accService.GetEmailDetails(MessageId, userId);

            if (email == null)
            {
                return NotFound();
            }

            // Pass the email details to the view
            return View(email);
            //return View(new List<InboxViewModel> { email });
        }

        [Authorize]
        public async Task<IActionResult> GetUnreadMail()
        {
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            var userId = await _accService.GetMailUserId(userEmail);
            
            var unreadCountModel = await _accService.GetUnreadEmailCount(userId);
            var unreadCount = unreadCountModel?.UnreadCount ?? 0;
            return Json(new { unreadCount });

        }

        [Authorize]
        public async Task<IActionResult> trash()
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

            var trashItems = await _accService.GetTrashbox(userId)
                ?? new List<InboxViewModel>();

            return View(trashItems);
        }

        [Authorize]
        public async Task<IActionResult> UpdateListTrash(string MessageId)
        {
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            bool isSuccess = await _accService.moveTrash(MessageId);

            if (isSuccess)
            {
                // Successfully moved to Trash, redirect back to Inbox or wherever you want
                return RedirectToAction("Index", "Home");
            }
            else
            {
                // If failed, maybe show an error or reload with a message
                TempData["ErrorMessage"] = "Failed to move the email to Trash.";
                return RedirectToAction("Index", "Home");
            }
        }

        [Authorize]
        public async Task<IActionResult> MoveToInbox(string MessageId)
        {
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            bool isSuccess = await _accService.moveToInbox(MessageId);

            if (isSuccess)
            {
                // Successfully moved to Trash, redirect back to Inbox or wherever you want
                return RedirectToAction("Trash", "Home");
            }
            else
            {
                // If failed, maybe show an error or reload with a message
                TempData["ErrorMessage"] = "Failed to move the email to Trash.";
                return RedirectToAction("Trash", "Home");
            }
        }

        [Authorize]
        public async Task<IActionResult> DeleteEmail(string MessageId)
        {
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);

            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            bool isSuccess = await _accService.DeleteEmail(MessageId);

            if (isSuccess)
            {
                // Successfully moved to Trash, redirect back to Inbox or wherever you want
                return RedirectToAction("Trash", "Home");
            }
            else
            {
                // If failed, maybe show an error or reload with a message
                TempData["ErrorMessage"] = "Failed to move the email to Trash.";
                return RedirectToAction("Trash", "Home");
            }
        }



        //public async Task<IActionResult> DownloadAttachment(int id, string fileName)
        //{
        //    var attachment = await _accService.GetAttachment(id, fileName);

        //    if (attachment == null)
        //    {
        //        return NotFound();
        //    }

        //    var stream = System.IO.File.OpenRead(attachment.FilePath);
        //    return File(stream, attachment.ContentType, attachment.FileName);
        //}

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
