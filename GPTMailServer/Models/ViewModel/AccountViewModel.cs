using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace GPTMailServer.Models.ViewModel
{
    public class AccountViewModel
    {
        public class User
        {
            public required string EmailAddress { get; set; }
            public required string Password { get; set; }
            public bool RememberMe { get; set; }
        }
        public class RegisterViewModel
        {
            public required string Name { get; set; }
            public required string EmailAddress { get; set; }
            public required string Password { get; set; }
            public required string ConfirmPassword { get; set; }
        }

    }
}