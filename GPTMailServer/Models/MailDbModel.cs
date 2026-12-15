using System.ComponentModel.DataAnnotations;

namespace GPTMailServer.Models
{
    /// <summary>
    /// Database entities. MailDbContext maps them to lower-case tables and columns, and the EF Core
    /// migrations in Data/Migrations create and update the schema at startup.
    /// </summary>
    public class MailDbModel
    {
        public class MailUser
        {
            public long mailuserid { get; set; }
            public required string fullname { get; set; }
            public char gender { get; set; }
            public DateOnly dateofbirth { get; set; }
            /// <summary>Mobile number in international (E.164) form, for example +9779841000000.</summary>
            public required string mobileno { get; set; }
            [EmailAddress]
            public string? recoveryemail { get; set; }
            [EmailAddress]
            public required string emailaddress { get; set; }
            public required string passwordhash { get; set; }
            public required string salt { get; set; }
            public bool isactive { get; set; } = true;
            public bool isdelete { get; set; } = false;
            public DateTime createdat { get; set; } = DateTime.UtcNow;

            /// <summary>The mail domain this account belongs to; emailaddress always ends with its name.</summary>
            public long domainlistid { get; set; }
            public DomainList? Domain { get; set; }
        }

        /// <summary>A mail domain this server receives mail for. One server can host many domains.</summary>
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
            public long inboxid { get; set; }
            public long mailuserid { get; set; }
            public required string senderemail { get; set; }
            public string? sendername { get; set; }
            public string? subject { get; set; }
            public string? body { get; set; }
            public string? htmlbody { get; set; }
            public string? rawpath { get; set; }
            public bool isread { get; set; } = false;
            public bool isstarred { get; set; } = false;
            public bool isimportant { get; set; } = false;
            public bool istrash { get; set; } = false;
            public bool isdeleted { get; set; } = false;
            public bool hasattachments { get; set; } = false;
            public bool isspam { get; set; } = false;
            public DateTime receivedat { get; set; }
            public required string messageid { get; set; }
            public string? inreplyto { get; set; }
            public string? threadid { get; set; }
            public Dictionary<string, string>? headers { get; set; } = new Dictionary<string, string>();
            public List<InboxAttachment> attachments { get; set; } = new List<InboxAttachment>();
        }

        public class InboxAttachment
        {
            public long inboxattachmentsid { get; set; }
            public long inboxid { get; set; }
            public required string filename { get; set; }
            public string? filepath { get; set; }
            public long filesize { get; set; }
            public string? contenttype { get; set; }
            public int downloadcount { get; set; } = 0;
            public DateTime createdat { get; set; } = DateTime.UtcNow;
            public string? hashsha256 { get; set; }
            public bool isinline { get; set; } = false;
            public string? contentid { get; set; }
        }

        public class SentBox
        {
            public long sentboxid { get; set; }
            public long mailuserid { get; set; }
            public string? subject { get; set; }
            public string? body { get; set; }
            public string? htmlbody { get; set; }
            public DateTime sentat { get; set; } = DateTime.UtcNow;
            public bool isstarred { get; set; } = false;
            public bool isimportant { get; set; } = false;
            public bool hasattachments { get; set; } = false;
            public bool isdelete { get; set; } = false;
            public required string messageid { get; set; }
            public string? inreplyto { get; set; }
            public string? threadid { get; set; }
            public Dictionary<string, string>? headers { get; set; } = new Dictionary<string, string>();
            public string deliverystatus { get; set; } = "sent";

            public List<SentBoxRecipient> Recipients { get; set; } = new List<SentBoxRecipient>();
            public List<SentBoxAttachment> Attachments { get; set; } = new List<SentBoxAttachment>();
        }

        public class SentBoxRecipient
        {
            public long sentboxrecipientsid { get; set; }
            public long sentboxid { get; set; }
            public required string email { get; set; }
            public string? name { get; set; }
            public required string type { get; set; } // "to", "cc", or "bcc"
            public string deliverystatus { get; set; } = "sent";
            public bool readreceipt { get; set; } = false;
            public DateTime? readat { get; set; }
        }

        public class SentBoxAttachment
        {
            public long sentboxattachmentsid { get; set; }
            public long sentboxid { get; set; }
            public required string filename { get; set; }
            public string? filepath { get; set; }
            public long filesize { get; set; }
            public string? contenttype { get; set; }
            public int downloadcount { get; set; } = 0;
            public DateTime createdat { get; set; } = DateTime.UtcNow;
            public string? hashsha256 { get; set; }
            public bool isinline { get; set; } = false;
            public string? contentid { get; set; }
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
            public string? MessageId { get; set; }
            public string? InReplyTo { get; set; }
            public string? ThreadId { get; set; }
            public Dictionary<string, string>? Headers { get; set; } = new Dictionary<string, string>();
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
            public string DeliveryStatus { get; set; } = "draft";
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

        /// <summary>A message waiting in the built-in delivery queue (raw, already DKIM-signed).</summary>
        public class OutboundMessage
        {
            public long outboundmessageid { get; set; }
            public long? sentboxid { get; set; }
            public required string mailfrom { get; set; }
            public required byte[] rawmessage { get; set; }
            public DateTime createdat { get; set; } = DateTime.UtcNow;
            public List<OutboundRecipient> Recipients { get; set; } = new List<OutboundRecipient>();
        }

        /// <summary>One envelope recipient of a queued message and its delivery state.</summary>
        public class OutboundRecipient
        {
            public long outboundrecipientid { get; set; }
            public long outboundmessageid { get; set; }
            public required string address { get; set; }
            public required string domain { get; set; }
            public string status { get; set; } = OutboundStatus.Pending;
            public int attempts { get; set; }
            public DateTime nextattemptat { get; set; } = DateTime.UtcNow;
            public DateTime? lastattemptat { get; set; }
            public string? lasterror { get; set; }
            public DateTime? lockeduntil { get; set; }

            public OutboundMessage? Message { get; set; }
        }

        public static class OutboundStatus
        {
            public const string Pending = "pending";
            public const string Sent = "sent";
            public const string Failed = "failed";
        }
    }
}
