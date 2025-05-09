using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Npgsql;

namespace GPTMailServer.Models
{
    public class MailDbModel
    {
        public class MailUser
        {
            [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
            [Column(TypeName = "bigserial")]
            public long mailuserid { get; set; }
            public required string fullname { get; set; }
            public char gender { get; set; }
            public DateOnly dateofbirth { get; set; }
            public required decimal mobileno { get; set; }
            [EmailAddress]
            public string? recoveryemail { get; set; }
            [EmailAddress]
            public required string emailaddress { get; set; }
            public required string passwordhash { get; set; }
            public required string salt { get; set; }
            public bool isactive { get; set; } = true;
            public bool isdelete { get; set; } = false;
        }
        public class UserData
        {
            public long? MailUserId { get; set; }
            public string? EmailAddress { get; set; } 

        }

        public class loginViewData
        { 
            public long MailUserId { get; set; }
            public required string EmailAddress { get; set; }
            public required string FullName { get; set; }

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
            public long inboxid { get; set; }
            public long mailuserid { get; set; }
            public required string senderemail { get; set; }
            public string? sendername { get; set; }
            public string? subject { get; set; }
            public string? body { get; set; }
            public bool isread { get; set; } = false;
            public bool isstarred { get; set; } = false;
            public bool isimportant { get; set; } = false;
            public bool istrash { get; set; } = false;
            public bool isdeleted { get; set; } = false;
            public bool hasattachments { get; set; } = false;
            public DateTime receivedat { get; set; } 
            public List<string> labels { get; set; } = new List<string>();
            public required string messageid { get; set; }
            public string? inreplyto { get; set; }
            public string? threadid { get; set; }
            public Dictionary<string, string> headers { get; set; } = new Dictionary<string, string>();
            public List<InboxAttachment> attachments { get; set; } = new List<InboxAttachment>();
        }

        public class InboxAttachment
        {
            public long inboxattachmentsid { get; set; }
            public long inboxid { get; set; }

            [System.ComponentModel.DataAnnotations.Required]
            [System.ComponentModel.DataAnnotations.StringLength(255)]
            public required string filename { get; set; }

            public uint filedata { get; set; } // OID reference (uint in C# maps to OID in PostgreSQL)

            public long filesize { get; set; } // in bytes

            [System.ComponentModel.DataAnnotations.StringLength(100)]
            public string? contenttype { get; set; }

            public int downloadcount { get; set; } = 0;

            public DateTime createdat { get; set; } = DateTime.UtcNow;

            [System.ComponentModel.DataAnnotations.StringLength(64)]
            public string? hashsha256 { get; set; }

            public bool isinline { get; set; } = false;

            [System.ComponentModel.DataAnnotations.StringLength(255)]
            public string? contentid { get; set; }

        }

        public class SentBox
        {
            public long sentboxid { get; set; }
            public long mailuserid { get; set; }
            public string? subject { get; set; }
            public string? body { get; set; }
            public DateTime sentat { get; set; } = DateTime.UtcNow;
            public bool isstarred { get; set; } = false;
            public bool isimportant { get; set; } = false;
            public bool hasattachments { get; set; } = false;
            public List<string> labels { get; set; } = new List<string>();
            public required string messageid { get; set; }
            public string? inreplyto { get; set; }
            public string ?threadid { get; set; }
            public Dictionary<string, string> headers { get; set; } = new Dictionary<string, string>();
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
