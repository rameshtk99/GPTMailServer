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
        public class InboxViewModel
        {
            public long InboxId { get; set; }
            public required string SenderEmail { get; set; }
            public string? SenderName { get; set; }
            public string? Subject { get; set; }
            public string? BodySnippet { get; set; }
            public DateTime ReceivedAt { get; set; }
            public bool IsRead { get; set; }
            public bool IsStarred { get; set; }
            public bool HasAttachments { get; set; }
        }
    }
}