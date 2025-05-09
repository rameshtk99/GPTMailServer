using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace GPTMailServer.Models.ViewModel
{
    public class AccountViewModel
    {
        public class User
        {
            public string? ErrorMessage { get; set; }
            public required string EmailAddress { get; set; }
            public required string Password { get; set; } 
            public bool RememberMe { get; set; }
        }
        public class RegisterViewModel
        {
            public string? ErrorMessage { get; set; }
            public required string FullName { get; set; }
            public char Gender { get; set; }
            public DateOnly DateOfBirth { get; set; }
            public required decimal MobileNo { get; set; } // or string if you need to preserve leading zeros
            [EmailAddress]
            [Required(ErrorMessage = "Email is required.")]
            public required string EmailAddress { get; set; }
            public required string PasswordHash { get; set; }
            public required string ConfirmPassword { get; set; }
        }
        public class InBoxViewModel
        {
            public required string MessageId { get; set; }
            public required string SenderEmail { get; set; }
            public string? Header { get; set; }
            public string? SenderName { get; set; }
            public string? Subject { get; set; }
            public string? BodySnippet { get; set; }
            public DateTime ReceivedAt { get; set; }
            public required Dictionary<string, string> Headers { get; set; }
            public bool IsRead { get; set; }
            public bool IsStarred { get; set; }
            public bool HasAttachments { get; set; }
            // Add this property for attachments
            public List<AttachmentViewModel> Attachments { get; set; } = new List<AttachmentViewModel>();

            public class AttachmentViewModel
            {
                public string? FileName { get; set; }
                public long FileSize { get; set; }
                public string? ContentType { get; set; }
                public string? FilePath { get; set; }  // Optional: for actual file access
            }
        }
        public class SentBoxViewModel
        {
            public required string MessageId { get; set; }
            public string? Subject { get; set; }
            public string? BodySnippet { get; set; }
            public DateTime SentAt { get; set; }
            public required Dictionary<string, string> Headers { get; set; }
            public bool IsStarred { get; set; }
            public bool IsImportant { get; set; }
            public bool HasAttachments { get; set; }
            public string DeliveryStatus { get; set; } = "sent";
            public List<SentBoxRecipientViewModel> Recipients { get; set; } = new List<SentBoxRecipientViewModel>();
            public List<SentBoxAttachmentViewModel> Attachments { get; set; } = new List<SentBoxAttachmentViewModel>();
        }
        public class SentBoxRecipientViewModel
        {
            public required string Email { get; set; }
            public string? Name { get; set; }
            public required string Type { get; set; } // "to", "cc", or "bcc"
            public string DeliveryStatus { get; set; } = "sent";
            public bool ReadReceipt { get; set; } = false;
            public DateTime? ReadAt { get; set; }
        }
        public class SentBoxAttachmentViewModel
        {
            public required string FileName { get; set; }
            public string? FilePath { get; set; }
            public long FileSize { get; set; }
            public string? ContentType { get; set; }
            public int DownloadCount { get; set; } = 0;
            public bool IsInline { get; set; } = false;
        }

        public class unreadEmailCount
        {
            public int UnreadCount { get; set; }
        }
    }

    public class ComposeViewModel
    {
        [EmailAddress(ErrorMessage = "Invalid email address")]
        public string? Sender { get; set; } 
        public object? SenderName { get; set; }

        [EmailAddress(ErrorMessage = "Invalid email address")]
        public List<string>? To { get; set; }

        [EmailAddress(ErrorMessage = "Invalid email address")]
        public List<string>? Cc { get; set; }

        [EmailAddress(ErrorMessage = "Invalid email address")]
        public List<string>? Bcc { get; set; }

        public string? Subject { get; set; }

        public string? Body { get; set; }

        public List<IFormFile>? Attachments { get; set; } = new List<IFormFile>();
    }
}