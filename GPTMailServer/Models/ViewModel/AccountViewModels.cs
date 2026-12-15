using System.ComponentModel.DataAnnotations;

namespace GPTMailServer.Models.ViewModel
{
    public class LoginViewModel
    {
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(100)]
        [Display(Name = "Email")]
        public string EmailAddress { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your password.")]
        [DataType(DataType.Password)]
        [StringLength(128)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Stay signed in")]
        public bool RememberMe { get; set; }

        public string? ReturnUrl { get; set; }
    }

    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Enter your full name.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "Use 2 to 100 characters.")]
        [Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a gender.")]
        [RegularExpression("^[MFO]$", ErrorMessage = "Choose a gender.")]
        public string Gender { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your date of birth.")]
        [DataType(DataType.Date)]
        [Display(Name = "Date of birth")]
        public DateOnly? DateOfBirth { get; set; }

        [Required(ErrorMessage = "Enter your mobile number.")]
        [StringLength(20)]
        [Display(Name = "Mobile number")]
        public string MobileNo { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a user name.")]
        [RegularExpression(@"^(?!.*\.\.)[A-Za-z0-9](?:[A-Za-z0-9._-]{0,62}[A-Za-z0-9])?$", ErrorMessage = "Use letters, numbers, dots, dashes or underscores, with no two dots in a row.")]
        [Display(Name = "User name")]
        public string UserName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a domain.")]
        [StringLength(100)]
        public string Domain { get; set; } = string.Empty;

        [EmailAddress(ErrorMessage = "Enter a valid recovery email.")]
        [StringLength(100)]
        [Display(Name = "Recovery email (optional)")]
        public string? RecoveryEmail { get; set; }

        [Required(ErrorMessage = "Choose a password.")]
        [StringLength(128, MinimumLength = 8, ErrorMessage = "Use 8 or more characters.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirm your password.")]
        [Compare(nameof(Password), ErrorMessage = "Those passwords didn't match.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public IReadOnlyList<string> Domains { get; set; } = Array.Empty<string>();
    }
}
