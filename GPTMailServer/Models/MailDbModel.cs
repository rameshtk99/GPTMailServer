using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components.Forms;
using Org.BouncyCastle.Asn1.Mozilla;

namespace GPTMailServer.Models
{
    public class MailDbModel
    {
        public class MailUser
        {
            public long MailUserId { get; set; }
            public required string FullName { get; set; }
            public required string EmailAddress { get; set; }
            public required string PasswordHash { get; set; }
            public required string Salt { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public bool IsActive { get; set; } = true;
            public bool IsDelete { get; set; } = false;
        }

        public class DomainList
        {
            public long DomainListId { get; set; }
            public required string DomainName { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public bool IsActive { get; set; } = true;
            public bool IsDelete { get; set; } = false;
        }

        public class Inbox
        {
            public long InboxId { get; set; }
            public long MailUserId { get; set; }
            public required string SenderEmail { get; set; }
            public string? SenderName { get; set; }
            public string? Subject { get; set; }
            public string? Body { get; set; }
            public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
            public bool IsRead { get; set; } = false;
            public bool IsStarred { get; set; } = false;
            public bool IsImportant { get; set; } = false;
            public bool HasAttachments { get; set; } = false;
            public List<string> Labels { get; set; } = new List<string>();
            public string? MessageId { get; set; }
            public string? InReplyTo { get; set; }
            public string? ThreadId { get; set; }
            public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>();

            public List<InboxAttachment> Attachments { get; set; } = new List<InboxAttachment>();
        }

        public class InboxAttachment
        {
            public long InboxAttachmentsId { get; set; }
            public long InboxId { get; set; }
            public string? FileName { get; set; }
            public string? FilePath { get; set; }
            public long FileSize { get; set; }
            public string? ContentType { get; set; }
            public int DownloadCount { get; set; } = 0;
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public string? HashSha256 { get; set; }
            public bool IsInline { get; set; } = false;
            public string? ContentId { get; set; }
        }

        public class SentBox
        {
            public long SentBoxId { get; set; }
            public long MailUserId { get; set; }
            public string? Subject { get; set; }
            public string? Body { get; set; }
            public DateTime SentAt { get; set; } = DateTime.UtcNow;
            public bool IsStarred { get; set; } = false;
            public bool IsImportant { get; set; } = false;
            public bool HasAttachments { get; set; } = false;
            public List<string> Labels { get; set; } = new List<string>();
            public string? MessageId { get; set; }
            public string? InReplyTo { get; set; }
            public string ?ThreadId { get; set; }
            public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>();
            public string DeliveryStatus { get; set; } = "sent";

            public List<SentBoxRecipient> Recipients { get; set; } = new List<SentBoxRecipient>();
            public List<SentBoxAttachment> Attachments { get; set; } = new List<SentBoxAttachment>();
        }

        public class SentBoxRecipient
        {
            public long SentBoxRecipientsId { get; set; }
            public long SentBoxId { get; set; }
            public required string Email { get; set; }
            public string? Name { get; set; }
            public required string Type { get; set; } // "to", "cc", or "bcc"
            public string DeliveryStatus { get; set; } = "sent";
            public bool ReadReceipt { get; set; } = false;
            public DateTime? ReadAt { get; set; }
        }

        public class SentBoxAttachment
        {
            public long SentBoxAttachmentsId { get; set; }
            public long SentBoxId { get; set; }
            public string? FileName { get; set; }
            public string? FilePath { get; set; }
            public long FileSize { get; set; }
            public string? ContentType { get; set; }
            public int DownloadCount { get; set; } = 0;
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public string? HashSha256 { get; set; }
            public bool IsInline { get; set; } = false;
            public string? ContentId { get; set; }
        }

        public class DraftsBox
        {
            public long DraftsBoxId { get; set; }
            public long MailUserId { get; set; }
            public string? Subject { get; set; }
            public string? Body { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public bool IsStarred { get; set; } = false;
            public bool IsImportant { get; set; } = false;
            public bool HasAttachments { get; set; } = false;
            public List<string> Labels { get; set; } = new List<string>();
            public string? MessageId { get; set; }
            public string? InReplyTo { get; set; }
            public string? ThreadId { get; set; }
            public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>();
            public string Status { get; set; } = "Que";

            public List<DraftsBoxRecipient> Recipients { get; set; } = new List<DraftsBoxRecipient>();
            public List<DraftBoxAttachment> Attachments { get; set; } = new List<DraftBoxAttachment>();
        }

        public class DraftsBoxRecipient
        {
            public long DraftsBoxRecipientsId { get; set; }
            public long DraftsBoxId { get; set; }
            public required string Email { get; set; }
            public string? Name { get; set; }
            public required string Type { get; set; } // "to", "cc", or "bcc"
            public string DeliveryStatus { get; set; } = "sent";
            public bool ReadReceipt { get; set; } = false;
            public DateTime? ReadAt { get; set; }
        }

        public class DraftBoxAttachment
        {
            public long DraftBoxAttachmentsId { get; set; }
            public long DraftsBoxId { get; set; }
            public string? FileName { get; set; }
            public string? FilePath { get; set; }
            public long FileSize { get; set; }
            public required string ContentType { get; set; }
            public int DownloadCount { get; set; } = 0;
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public string? HashSha256 { get; set; }
            public bool IsInline { get; set; } = false;
            public string? ContentId { get; set; }
        }
    }
    
}
