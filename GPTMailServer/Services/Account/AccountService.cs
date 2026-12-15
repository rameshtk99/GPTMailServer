using GPTMailServer.Data.Repositories;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Security;
using PhoneNumbers;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Account
{
    public sealed record RegisterResult(bool Success, string? Error, MailUser? User);

    public class AccountService
    {
        private static readonly PhoneNumberUtil PhoneUtil = PhoneNumberUtil.GetInstance();

        private readonly AccountRepository _accounts;
        private readonly ILogger<AccountService> _logger;

        public AccountService(AccountRepository accounts, ILogger<AccountService> logger)
        {
            _accounts = accounts;
            _logger = logger;
        }

        /// <summary>Checks the password and upgrades an old-style hash to PBKDF2 on a successful sign-in.</summary>
        public async Task<MailUser?> SignInAsync(string email, string password, CancellationToken ct = default)
        {
            var user = await _accounts.FindActiveByEmailAsync(email, ct);
            if (user == null)
            {
                // Spend about the same time as a real check so the response time doesn't reveal which emails exist.
                PasswordHasher.Verify(password, PasswordHasher.DummyHash, null);
                return null;
            }

            var result = PasswordHasher.Verify(password, user.passwordhash, user.salt);
            if (result == PasswordVerification.Failed)
            {
                return null;
            }

            if (result == PasswordVerification.SuccessRehashNeeded)
            {
                await _accounts.UpdatePasswordAsync(user.mailuserid, PasswordHasher.Hash(password), PasswordHasher.ModernSaltMarker, ct);
                _logger.LogInformation("Upgraded the password hash for user {UserId}", user.mailuserid);
            }

            return user;
        }

        public async Task<RegisterResult> RegisterAsync(RegisterViewModel model, CancellationToken ct = default)
        {
            var domain = model.Domain.Trim().ToLowerInvariant();
            var rules = await _accounts.GetSignUpRulesAsync(domain, ct);
            if (rules == null || !rules.AllowSignUp)
            {
                // A domain where sign-up is off looks the same as an unknown one, so client domains are not revealed.
                return new RegisterResult(false, "Choose one of the listed domains.", null);
            }

            if (rules.MaxUsers is int max && await _accounts.CountMailboxesAsync(rules.DomainId, ct) >= max)
            {
                return new RegisterResult(false, "No more accounts can be created on this domain. Contact the administrator.", null);
            }

            var email = $"{model.UserName.Trim().ToLowerInvariant()}@{domain}";
            if (email.Length > 100)
            {
                return new RegisterResult(false, "That email address is too long.", null);
            }

            if (await _accounts.EmailExistsAsync(email, ct))
            {
                return new RegisterResult(false, "That user name is taken. Try another.", null);
            }

            if (!TryParseMobile(model.MobileNo, out var mobile))
            {
                return new RegisterResult(false, "Enter a valid mobile number.", null);
            }

            var dob = model.DateOfBirth!.Value;
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (dob > today || dob < today.AddYears(-130))
            {
                return new RegisterResult(false, "Enter a valid date of birth.", null);
            }

            var user = new MailUser
            {
                fullname = model.FullName.Trim(),
                gender = model.Gender[0],
                dateofbirth = dob,
                mobileno = mobile,
                recoveryemail = string.IsNullOrWhiteSpace(model.RecoveryEmail) ? null : model.RecoveryEmail.Trim(),
                emailaddress = email,
                passwordhash = PasswordHasher.Hash(model.Password),
                salt = PasswordHasher.ModernSaltMarker,
                isactive = true,
                isdelete = false,
                domainlistid = rules.DomainId
            };

            try
            {
                await _accounts.AddAsync(user, ct);
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                // Two sign-ups for the same name at the same moment: the unique index decides.
                return new RegisterResult(false, "That user name is taken. Try another.", null);
            }

            return new RegisterResult(true, null, user);
        }

        /// <summary>
        /// Accepts Nepali numbers with or without +977, and international numbers with a + prefix,
        /// and returns the number in E.164 form (for example +9779841000000).
        /// </summary>
        internal static bool TryParseMobile(string? input, out string e164)
        {
            e164 = string.Empty;
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            try
            {
                var number = PhoneUtil.Parse(input, "NP");
                if (!PhoneUtil.IsValidNumber(number))
                {
                    return false;
                }

                e164 = PhoneUtil.Format(number, PhoneNumberFormat.E164);
                return true;
            }
            catch (NumberParseException)
            {
                return false;
            }
        }
    }
}
