using System.ComponentModel.DataAnnotations;

namespace GPTMailServer.Models.ViewModel
{
    public enum MasterSettingsTab
    {
        Clients,
        Domains,
        Activity
    }

    public sealed record ClientRow(long ClientId, string Name, string? ContactPerson, string? Phone, string? Email, bool IsActive, int Domains, int Mailboxes);

    public sealed record DomainRow(
        long DomainId, string DomainName, long ClientId, string ClientName, bool IsActive, bool ClientActive,
        bool HasDkim, bool AllowSignUp, int Mailboxes, int? MaxUsers, DateTime CreatedAt);

    public sealed record MailboxRow(long MailUserId, string FullName, string EmailAddress, bool IsActive, DateTime CreatedAt);

    public sealed record ApiKeyRow(long ApiKeyId, string Name, string KeyPrefix, DateTime CreatedAt, DateTime? LastUsedAt, bool IsRevoked);

    public sealed record AuditRow(DateTime CreatedAt, string ActorEmail, string Action, string Entity, string? EntityKey, string? Details, string? IpAddress);

    public class ClientForm
    {
        public long ClientId { get; set; }

        [Required(ErrorMessage = "Enter the client's name.")]
        [StringLength(200, MinimumLength = 2, ErrorMessage = "Use 2 to 200 characters.")]
        [Display(Name = "Client name")]
        public string Name { get; set; } = string.Empty;

        [StringLength(200)]
        [Display(Name = "Contact person")]
        public string? ContactPerson { get; set; }

        [StringLength(30)]
        [Display(Name = "Phone")]
        public string? Phone { get; set; }

        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(320)]
        [Display(Name = "Contact email")]
        public string? Email { get; set; }

        [StringLength(500)]
        public string? Address { get; set; }

        [StringLength(2000)]
        public string? Notes { get; set; }
    }

    public class ClientPageViewModel
    {
        public ClientForm Form { get; set; } = new();
        public bool IsNew => Form.ClientId == 0;
        public bool IsActive { get; set; } = true;
        public IReadOnlyList<DomainRow> Domains { get; set; } = Array.Empty<DomainRow>();
        public IReadOnlyList<ApiKeyRow> ApiKeys { get; set; } = Array.Empty<ApiKeyRow>();

        /// <summary>A key that was just created; shown once and never stored.</summary>
        public string? NewApiKey { get; set; }
    }

    public class DomainForm
    {
        public long DomainId { get; set; }

        [Required(ErrorMessage = "Choose the client.")]
        [Range(1, long.MaxValue, ErrorMessage = "Choose the client.")]
        [Display(Name = "Client")]
        public long ClientId { get; set; }

        [Required(ErrorMessage = "Enter the domain, for example abc.com.np.")]
        [StringLength(253)]
        [Display(Name = "Domain")]
        public string DomainName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a DKIM selector.")]
        [RegularExpression("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$", ErrorMessage = "Use letters, numbers and dashes.")]
        [Display(Name = "DKIM selector")]
        public string DkimSelector { get; set; } = "default";

        [Display(Name = "Allow sign-up")]
        public bool AllowSignUp { get; set; }

        [Range(1, 1_000_000, ErrorMessage = "Enter a number from 1, or leave it empty for no limit.")]
        [Display(Name = "Mailbox limit")]
        public int? MaxUsers { get; set; }

        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(320)]
        [Display(Name = "Postmaster mailbox")]
        public string? PostmasterAddress { get; set; }

        [StringLength(2000)]
        public string? Notes { get; set; }
    }

    public sealed record DnsRecordRow(string Type, string Host, string Value, string Purpose);

    public enum DnsCheckStatus
    {
        Ok,
        Warning,
        Missing,
        Error
    }

    public sealed record DnsCheckRow(string Type, string Host, DnsCheckStatus Status, string Found, string Message);

    public class DomainPageViewModel
    {
        public DomainForm Form { get; set; } = new();
        public bool IsNew => Form.DomainId == 0;
        public bool IsActive { get; set; } = true;
        public string ClientName { get; set; } = string.Empty;
        public bool ClientActive { get; set; } = true;
        public IReadOnlyList<ClientRow> Clients { get; set; } = Array.Empty<ClientRow>();
        public bool HasDkimKey { get; set; }
        public DateTime? DkimCreatedAt { get; set; }
        public string? PublicKey { get; set; }
        public IReadOnlyList<DnsRecordRow> DnsRecords { get; set; } = Array.Empty<DnsRecordRow>();
        public IReadOnlyList<DnsCheckRow>? DnsCheck { get; set; }
        public IReadOnlyList<MailboxRow> Mailboxes { get; set; } = Array.Empty<MailboxRow>();
        public MailboxForm NewMailbox { get; set; } = new();
    }

    public class MailboxForm
    {
        [Required(ErrorMessage = "Enter the person's or team's name.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "Use 2 to 100 characters.")]
        [Display(Name = "Name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter the user name (the part before @).")]
        [RegularExpression(@"^(?!.*\.\.)[A-Za-z0-9](?:[A-Za-z0-9._-]{0,62}[A-Za-z0-9])?$", ErrorMessage = "Use letters, numbers, dots, dashes or underscores, with no two dots in a row.")]
        [Display(Name = "User name")]
        public string UserName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Set a password.")]
        [StringLength(128, MinimumLength = 8, ErrorMessage = "Use 8 or more characters.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [StringLength(20)]
        [Display(Name = "Mobile number (optional)")]
        public string? MobileNo { get; set; }
    }

    public class ResetPasswordForm
    {
        [Required(ErrorMessage = "Set a new password.")]
        [StringLength(128, MinimumLength = 8, ErrorMessage = "Use 8 or more characters.")]
        [DataType(DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;
    }

    public class ActivityPageViewModel
    {
        public IReadOnlyList<AuditRow> Entries { get; set; } = Array.Empty<AuditRow>();
    }

    public class ClientsPageViewModel
    {
        public IReadOnlyList<ClientRow> Clients { get; set; } = Array.Empty<ClientRow>();
    }

    public class DomainsPageViewModel
    {
        public IReadOnlyList<DomainRow> Domains { get; set; } = Array.Empty<DomainRow>();
    }
}
