using GPTMailServer.Infrastructure;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Mail;
using Microsoft.AspNetCore.Mvc;

namespace GPTMailServer.Views.Shared.Components
{
    public sealed class FolderNavModel
    {
        public MailboxFolder? Active { get; init; }
        public required FolderCounts Counts { get; init; }
    }

    /// <summary>The left-hand folder list with unread counts.</summary>
    public class FolderNavViewComponent : ViewComponent
    {
        private readonly MailboxService _mailbox;

        public FolderNavViewComponent(MailboxService mailbox)
        {
            _mailbox = mailbox;
        }

        public async Task<IViewComponentResult> InvokeAsync(MailboxFolder? active)
        {
            var counts = await _mailbox.GetCountsAsync(HttpContext.User.GetUserId(), HttpContext.RequestAborted);
            return View(new FolderNavModel { Active = active, Counts = counts });
        }
    }
}
