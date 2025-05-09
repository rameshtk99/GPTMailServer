using GPTMailServer.Models;
using GPTMailServer.Services.Account;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;
using System.Security.Claims;
using static GPTMailServer.Models.ViewModel.AccountViewModel;
using GPTMailServer.Models.ViewModel;
using static Org.BouncyCastle.Math.EC.ECCurve;
using System.ComponentModel.DataAnnotations;
using GPTMailServer.Services.Receive;
using GPTMailServer.Services.Send;
using Org.BouncyCastle.Cms;

namespace GPTMailServer.Controllers
{
    [Authorize]
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly AccountService _accService;
        private readonly MailDataValidation _validate;


        public HomeController(ILogger<HomeController> logger,AccountService accService, MailDataValidation validate, SendMail sendMail)
        {
            _logger = logger;
            _accService = accService;
            _validate = validate;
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
                ?? new List<InBoxViewModel>();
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
        public async Task<IActionResult> ToggleStar(string MessageId)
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

            // Get email from your data source
            var email = await _accService.MarkEmailAsStarred(MessageId);

            if (!email==true)
            {
                return NotFound();
            }

            // Pass the email details to the view
            return View(email);
            //return View(new List<InboxViewModel> { email });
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
                ?? new List<InBoxViewModel>();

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

        public async Task<IActionResult> starred() 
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

            var starredItems = await _accService.GetStarredBox(userId)
                ?? new List<InBoxViewModel>();

            return View(starredItems);
        }

        [Authorize]
        public IActionResult Compose()
        {
            return PartialView("_ComposeModal", new ComposeViewModel
            {
                Sender = User.FindFirstValue(ClaimTypes.Email),
                SenderName = User.Identity?.Name
            });
        }

        [Authorize]
        public async Task<IActionResult> sent()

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

            var sentItems = await _accService.GetSentbox(userId)
                ?? new List<SentBoxViewModel>();

            return View(sentItems);
        }
        [Authorize]
        public async Task<IActionResult> DeleteSentMessages(string MessageId)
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

        [HttpPost]
        [Authorize]
        public async Task<IActionResult> SendEmail([FromForm] ComposeViewModel emailRequest )
        {
            
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }

            
            if (emailRequest.To != null)
            {
                emailRequest.To = emailRequest.To
                .Where(To => !string.IsNullOrWhiteSpace(To) && new EmailAddressAttribute().IsValid(To))
                .ToList();
            }

            // Validate and clean CC Recipient list (if provided)
            if (emailRequest.Cc != null)
            {
                emailRequest.Cc = emailRequest.Cc
                    .Where(Cc => !string.IsNullOrWhiteSpace(Cc) && new EmailAddressAttribute().IsValid(Cc))
                    .ToList();
            }

            // Validate and clean BCC Recipient list (if provided)
            if (emailRequest.Bcc != null)
            {
                emailRequest.Bcc = emailRequest.Bcc
                    .Where(Bcc => !string.IsNullOrWhiteSpace(Bcc) && new EmailAddressAttribute().IsValid(Bcc))
                    .ToList();
            }


            // check the any valid receiver or not?
            bool hasValidEmail = (emailRequest.To != null && emailRequest.To.Any(r => new EmailAddressAttribute().IsValid(r)))
                  || (emailRequest.Cc != null && emailRequest.Cc.Any(c => new EmailAddressAttribute().IsValid(c)))
                  || (emailRequest.Bcc != null && emailRequest.Bcc.Any(b => new EmailAddressAttribute().IsValid(b)));

            if (!hasValidEmail)
            {
                return View("Invalid Receiver Email Address.");
            }

            // Set SenderName and sender email id if null
            if (emailRequest.SenderName == null || emailRequest.Sender == null)
            {
                emailRequest.SenderName = userName;
                emailRequest.Sender = userEmail;
            }


            try
            {
                bool isSent = false;
                
                isSent = await _accService.SendEmailAsyc(emailRequest);

                if (!isSent)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Failed to send email."
                    });
                }
                else
                {
                    // Successfully sent, redirect back to Inbox or wherever you want
                    return Json(new
                    {
                        success = true,
                        message = "Email sent successfully."
                    });
                }
                               }
            catch (Exception ex)
            {
                return Json(new
                {
                    success = false,
                    message = $"Error sending email: {ex.Message}"
                });
            }
        }

        [Authorize]
        public async Task<IActionResult> SentEmailDetail(string messageId)
        {
			var userName = User.Identity?.Name;
			var userEmail = User.FindFirstValue(ClaimTypes.Email);
			if (string.IsNullOrEmpty(userEmail))
			{
				await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
				return RedirectToAction("Login", "Account");
			}

            var messagedetails = await _accService.GetSentboxDetails(messageId, userEmail);

            return View(messagedetails);
		}

        [Authorize]
        public async Task<IActionResult> DownloadSentAttachment(string messageid, string id)
        {
            var userName = User.Identity?.Name;
            var userEmail = User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(userEmail))
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account");
            }
            if(string.IsNullOrEmpty(messageid) || string.IsNullOrEmpty(id))
            {
                return NotFound();
            }

            var attachment = await _accService.GetAttachment(messageid, id, userEmail);
            return attachment;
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
