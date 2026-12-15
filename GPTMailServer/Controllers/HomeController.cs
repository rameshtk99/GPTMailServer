using System.Diagnostics;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Infrastructure;
using GPTMailServer.Models;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Mail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace GPTMailServer.Controllers
{
    /// <summary>The mailbox pages. Every action works only on the signed-in user's own mail.</summary>
    [Authorize]
    public class HomeController : Controller
    {
        private const int MaxBulkIds = 500;

        private readonly MailboxService _mailbox;
        private readonly MailboxRepository _mail;
        private readonly ILogger<HomeController> _logger;

        public HomeController(MailboxService mailbox, MailboxRepository mail, ILogger<HomeController> logger)
        {
            _mailbox = mailbox;
            _mail = mail;
            _logger = logger;
        }

        private long UserId => User.GetUserId();

        // ---------- folders ----------

        [HttpGet]
        public Task<IActionResult> Index(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Inbox, q, page, ct);

        [HttpGet]
        public Task<IActionResult> Starred(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Starred, q, page, ct);

        [HttpGet]
        public Task<IActionResult> Sent(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Sent, q, page, ct);

        [HttpGet]
        public Task<IActionResult> Drafts(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Drafts, q, page, ct);

        [HttpGet]
        public Task<IActionResult> Spam(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Spam, q, page, ct);

        [HttpGet]
        public Task<IActionResult> Trash(string? q, int page = 1, CancellationToken ct = default) => FolderAsync(MailboxFolder.Trash, q, page, ct);

        private async Task<IActionResult> FolderAsync(MailboxFolder folder, string? q, int page, CancellationToken ct)
        {
            var model = await _mailbox.GetListAsync(UserId, folder, q, page, ct);
            return View("Mailbox", model);
        }

        // ---------- reading ----------

        /// <summary>Opens a received message. The old ?MessageId= links still work.</summary>
        [HttpGet]
        public async Task<IActionResult> EmailDetail(long? id, string? messageId, CancellationToken ct)
        {
            var inboxId = id ?? 0;
            if (inboxId == 0 && !string.IsNullOrWhiteSpace(messageId))
            {
                inboxId = await _mail.FindInboxIdByMessageIdAsync(UserId, messageId, ct);
            }

            var model = inboxId == 0 ? null : await _mailbox.GetInboxDetailAsync(UserId, inboxId, ct);
            return model == null ? NotFound() : View("Message", model);
        }

        [HttpGet]
        public async Task<IActionResult> SentEmailDetail(long? id, string? messageId, CancellationToken ct)
        {
            var sentId = id ?? 0;
            if (sentId == 0 && !string.IsNullOrWhiteSpace(messageId))
            {
                sentId = await _mail.FindSentIdByMessageIdAsync(UserId, messageId, ct);
            }

            var me = new MailAddressView { Email = User.GetEmail(), Name = User.GetDisplayName() };
            var model = sentId == 0 ? null : await _mailbox.GetSentDetailAsync(UserId, sentId, me, ct);
            return model == null ? NotFound() : View("Message", model);
        }

        /// <summary>
        /// The message body for the reading frame. The CSP allows no scripts, forms or plugins, and the
        /// frame is sandboxed without allow-scripts, so a hostile HTML email cannot run code or reach the session.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Body(string kind, long id, CancellationToken ct)
        {
            var html = await _mailbox.GetBodyDocumentAsync(UserId, kind, id, ct);
            if (html == null)
            {
                return NotFound();
            }

            Response.Headers[HeaderNames.ContentSecurityPolicy] =
                "default-src 'none'; img-src data: https: http:; style-src 'unsafe-inline'; font-src data: https:; form-action 'none'; base-uri 'none'; frame-ancestors 'self'";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            return Content(html, "text/html; charset=utf-8");
        }

        [HttpGet]
        public async Task<IActionResult> Attachment(string kind, long id, CancellationToken ct)
        {
            var file = await _mailbox.OpenAttachmentAsync(UserId, kind, id, ct);
            if (file == null)
            {
                return NotFound();
            }

            Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Always a download, never rendered in the app's origin.
            return File(file.Content, "application/octet-stream", file.FileName);
        }

        /// <summary>Kept for old links: downloads a Sent attachment by its id.</summary>
        [HttpGet]
        public Task<IActionResult> DownloadSentAttachment(string? messageid, long id, CancellationToken ct) => Attachment(MailKind.Sent, id, ct);

        [HttpGet]
        public async Task<IActionResult> GetUnreadMail(CancellationToken ct)
        {
            var counts = await _mailbox.GetCountsAsync(UserId, ct);
            return Json(new { unreadCount = counts.InboxUnread, spamUnread = counts.SpamUnread, drafts = counts.Drafts });
        }

        // ---------- changes ----------

        [HttpPost]
        public async Task<IActionResult> ToggleStar(string kind, long id, bool starred, CancellationToken ct)
        {
            var ids = new[] { id };
            var changed = kind == MailKind.Sent
                ? await _mail.SetSentStarAsync(UserId, ids, starred, ct)
                : await _mail.SetInboxStarAsync(UserId, ids, starred, ct);
            return Json(new { success = changed > 0 });
        }

        /// <summary>Toolbar actions on selected messages: read, unread, star, trash, restore, delete, spam, not spam.</summary>
        [HttpPost]
        public async Task<IActionResult> Bulk(string action, string kind, [FromForm(Name = "ids")] List<long>? ids, CancellationToken ct)
        {
            var list = (ids ?? new List<long>()).Where(i => i > 0).Distinct().Take(MaxBulkIds).ToList();
            if (list.Count == 0 && action != "emptytrash")
            {
                return Json(new { success = false, message = "Select at least one conversation." });
            }

            var userId = UserId;
            int changed;
            switch ((kind, action))
            {
                case (MailKind.Inbox, "read"): changed = await _mail.SetInboxReadAsync(userId, list, true, ct); break;
                case (MailKind.Inbox, "unread"): changed = await _mail.SetInboxReadAsync(userId, list, false, ct); break;
                case (MailKind.Inbox, "star"): changed = await _mail.SetInboxStarAsync(userId, list, true, ct); break;
                case (MailKind.Inbox, "unstar"): changed = await _mail.SetInboxStarAsync(userId, list, false, ct); break;
                case (MailKind.Inbox, "trash"): changed = await _mail.SetInboxTrashAsync(userId, list, true, ct); break;
                case (MailKind.Inbox, "restore"): changed = await _mail.SetInboxTrashAsync(userId, list, false, ct); break;
                case (MailKind.Inbox, "delete"): changed = await _mail.DeleteInboxForeverAsync(userId, list, ct); break;
                case (MailKind.Inbox, "spam"): changed = await _mail.SetSpamAsync(userId, list, true, ct); break;
                case (MailKind.Inbox, "notspam"): changed = await _mail.SetSpamAsync(userId, list, false, ct); break;
                case (_, "emptytrash"): changed = await _mail.EmptyTrashAsync(userId, ct); break;
                case (MailKind.Sent, "star"): changed = await _mail.SetSentStarAsync(userId, list, true, ct); break;
                case (MailKind.Sent, "unstar"): changed = await _mail.SetSentStarAsync(userId, list, false, ct); break;
                case (MailKind.Sent, "trash"):
                case (MailKind.Sent, "delete"): changed = await _mail.DeleteSentAsync(userId, list, ct); break;
                case (MailKind.Draft, "trash"):
                case (MailKind.Draft, "delete"):
                    changed = 0;
                    foreach (var id in list)
                    {
                        if (await _mailbox.DeleteDraftAsync(userId, id, ct)) changed++;
                    }

                    break;
                default:
                    return Json(new { success = false, message = "That action isn't available here." });
            }

            return Json(new { success = true, changed });
        }

        // ---------- compose ----------

        [HttpGet]
        public IActionResult Compose() => RedirectToAction(nameof(Index), new { compose = "new" });

        [HttpGet]
        public async Task<IActionResult> Draft(long id, CancellationToken ct)
        {
            var draft = await _mailbox.GetDraftAsync(UserId, id, ct);
            return draft == null ? NotFound() : Json(draft);
        }

        [HttpPost]
        [RequestSizeLimit(30 * 1024 * 1024)]
        public async Task<IActionResult> SaveDraft([FromForm] ComposeForm form, [FromForm(Name = "removeAttachmentIds")] List<long>? removeAttachmentIds, CancellationToken ct)
        {
            var result = await _mailbox.SaveDraftAsync(UserId, form, removeAttachmentIds, ct);
            return Json(new { success = result.Success, message = result.Error, draftId = result.DraftId });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteDraft(long id, CancellationToken ct)
        {
            var deleted = await _mailbox.DeleteDraftAsync(UserId, id, ct);
            return Json(new { success = deleted });
        }

        [HttpPost]
        [RequestSizeLimit(30 * 1024 * 1024)]
        public async Task<IActionResult> SendEmail([FromForm] ComposeForm form, CancellationToken ct)
        {
            try
            {
                var result = await _mailbox.SendAsync(UserId, form, ct);
                return Json(new { success = result.Success, message = result.Success ? "Message sent" : result.Error, sentId = result.SentBoxId });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Sending from the web app failed");
                return Json(new { success = false, message = "The message couldn't be sent. Try again." });
            }
        }

        /// <summary>Starts a Reply, Reply all or Forward as a draft and returns its id for the compose window.</summary>
        [HttpPost]
        public async Task<IActionResult> Respond(string kind, long id, string mode, CancellationToken ct)
        {
            if (mode is not ("reply" or "replyall" or "forward"))
            {
                return Json(new { success = false, message = "Unknown action." });
            }

            var result = await _mailbox.CreateResponseDraftAsync(UserId, kind, id, mode, ct);
            return Json(new { success = result.Success, message = result.Error, draftId = result.DraftId });
        }

        // ---------- misc ----------

        [HttpGet]
        public IActionResult Privacy() => View();

        [AllowAnonymous]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
