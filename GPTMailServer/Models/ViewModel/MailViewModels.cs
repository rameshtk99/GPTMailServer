namespace GPTMailServer.Models.ViewModel
{
    public enum MailboxFolder
    {
        Inbox,
        Starred,
        Sent,
        Drafts,
        Spam,
        Trash
    }

    /// <summary>Which table a list row or a message comes from.</summary>
    public static class MailKind
    {
        public const string Inbox = "inbox";
        public const string Sent = "sent";
        public const string Draft = "draft";
    }

    public sealed class MailListItem
    {
        public required string Kind { get; init; }
        public long Id { get; init; }
        public required string Correspondent { get; init; }
        public string? CorrespondentEmail { get; init; }
        public string Subject { get; init; } = string.Empty;
        public string Snippet { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public bool IsRead { get; init; } = true;
        public bool IsStarred { get; init; }
        public bool HasAttachments { get; init; }
        public string? Status { get; init; }
    }

    public sealed class FolderCounts
    {
        public int InboxUnread { get; init; }
        public int SpamUnread { get; init; }
        public int Drafts { get; init; }
    }

    public sealed class MailListViewModel
    {
        public MailboxFolder Folder { get; init; }
        public string? Search { get; init; }
        public int Page { get; init; } = 1;
        public int PageSize { get; init; } = 50;
        public int Total { get; init; }
        public IReadOnlyList<MailListItem> Items { get; init; } = Array.Empty<MailListItem>();

        public int FirstIndex => Total == 0 ? 0 : (Page - 1) * PageSize + 1;
        public int LastIndex => Math.Min(Page * PageSize, Total);
        public bool HasPrevious => Page > 1;
        public bool HasNext => Page * PageSize < Total;
    }

    public sealed class MailAddressView
    {
        public required string Email { get; init; }
        public string? Name { get; init; }
        public string Display => string.IsNullOrWhiteSpace(Name) ? Email : Name!;
    }

    public sealed class AttachmentView
    {
        public long Id { get; init; }
        public required string FileName { get; init; }
        public long Size { get; init; }
        public string? ContentType { get; init; }
        public required string DownloadUrl { get; init; }
    }

    public sealed class MailDetailViewModel
    {
        public required string Kind { get; init; }
        public long Id { get; init; }
        public MailboxFolder Folder { get; init; }
        public string Subject { get; init; } = string.Empty;
        public required MailAddressView From { get; init; }
        public IReadOnlyList<MailAddressView> To { get; init; } = Array.Empty<MailAddressView>();
        public IReadOnlyList<MailAddressView> Cc { get; init; } = Array.Empty<MailAddressView>();
        public IReadOnlyList<MailAddressView> Bcc { get; init; } = Array.Empty<MailAddressView>();
        public DateTime Date { get; init; }
        public bool IsStarred { get; init; }
        public bool IsTrash { get; init; }
        public bool IsSpam { get; init; }
        public bool HasHtml { get; init; }
        public string? TextBody { get; init; }
        public string? MessageId { get; init; }
        public string? SpfResult { get; init; }
        public string? DeliveryStatus { get; init; }
        public IReadOnlyList<MailAddressView> FailedRecipients { get; init; } = Array.Empty<MailAddressView>();
        public IReadOnlyList<AttachmentView> Attachments { get; init; } = Array.Empty<AttachmentView>();
    }

    public sealed class DraftViewModel
    {
        public long Id { get; init; }
        public string To { get; init; } = string.Empty;
        public string Cc { get; init; } = string.Empty;
        public string Bcc { get; init; } = string.Empty;
        public string Subject { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public IReadOnlyList<AttachmentView> Attachments { get; init; } = Array.Empty<AttachmentView>();
    }

    /// <summary>The compose window posts this form. Address fields are comma separated, like Gmail.</summary>
    public class ComposeForm
    {
        public string? To { get; set; }
        public string? Cc { get; set; }
        public string? Bcc { get; set; }
        public string? Subject { get; set; }

        /// <summary>HTML from the rich text editor. It is cleaned before sending.</summary>
        public string? Body { get; set; }

        public long? DraftId { get; set; }
        public string? InReplyTo { get; set; }
        public List<IFormFile> Attachments { get; set; } = new();
    }
}
