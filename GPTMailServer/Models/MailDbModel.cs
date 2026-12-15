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
            /// <summary>Asked on the sign-up page; empty for mailboxes an admin creates (for example info@).</summary>
            public DateOnly? dateofbirth { get; set; }
            /// <summary>Mobile number in international (E.164) form, for example +9779841000000. Empty for admin-created mailboxes.</summary>
            public string? mobileno { get; set; }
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

        /// <summary>A customer whose mail domains are hosted on this server (set up in Master Settings).</summary>
        public class Client
        {
            public long ClientId { get; set; }
            public required string Name { get; set; }
            public string? ContactPerson { get; set; }
            public string? Phone { get; set; }
            public string? Email { get; set; }
            public string? Address { get; set; }
            public string? Notes { get; set; }
            public bool IsActive { get; set; } = true;
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
            public List<DomainList> Domains { get; set; } = new();
        }

        /// <summary>A mail domain this server receives mail for. One server can host many domains, each owned by a client.</summary>
        public class DomainList
        {
            public long DomainListId { get; set; }
            public required string DomainName { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
            public bool IsActive { get; set; } = true;
            public bool IsDelete { get; set; } = false;

            public long ClientId { get; set; }
            public Client? Client { get; set; }

            /// <summary>DKIM selector; the public key is published at {selector}._domainkey.{domain}.</summary>
            public string DkimSelector { get; set; } = "default";
            /// <summary>DKIM private key (PEM), encrypted with ASP.NET Core Data Protection. Never shown or logged.</summary>
            public string? DkimPrivateKeyProtected { get; set; }
            /// <summary>The matching public key (base64 SubjectPublicKeyInfo) for the DNS record.</summary>
            public string? DkimPublicKey { get; set; }
            public DateTime? DkimCreatedAt { get; set; }

            /// <summary>When false, nobody can create an account on this domain from the sign-up page; an admin creates mailboxes.</summary>
            public bool AllowSignUp { get; set; }
            /// <summary>Most mailboxes this domain may have; null means no limit.</summary>
            public int? MaxUsers { get; set; }
            /// <summary>Local mailbox that receives postmaster@ and abuse@ mail for this domain; null uses SMTP:DefaultSenderId.</summary>
            public string? PostmasterAddress { get; set; }
            public string? Notes { get; set; }
        }

        /// <summary>An API key a client's own systems use to send mail through /api/mail, only from that client's domains.</summary>
        public class ClientApiKey
        {
            public long ClientApiKeyId { get; set; }
            public long ClientId { get; set; }
            public Client? Client { get; set; }
            public required string Name { get; set; }
            /// <summary>First characters of the key, shown so the admin can tell keys apart.</summary>
            public required string KeyPrefix { get; set; }
            /// <summary>SHA-256 of the full key (hex). The key itself is shown once and never stored.</summary>
            public required string KeyHash { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
            public DateTime? LastUsedAt { get; set; }
            public bool IsRevoked { get; set; }
        }

        /// <summary>Who changed what in Master Settings, and when.</summary>
        public class AuditLog
        {
            public long AuditLogId { get; set; }
            public required string ActorEmail { get; set; }
            public required string Action { get; set; }
            public required string Entity { get; set; }
            public string? EntityKey { get; set; }
            public string? Details { get; set; }
            public string? IpAddress { get; set; }
            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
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
