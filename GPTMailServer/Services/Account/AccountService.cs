using GPTMailServer.Data.Repositories;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Options;
using GPTMailServer.Services.Security;
using Microsoft.Extensions.Options;
using PhoneNumbers;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Account
{
    public sealed record RegisterResult(bool Success, string? Error, MailUser? User);

    public class AccountService
    {
        private static readonly PhoneNumberUtil PhoneUtil = PhoneNumberUtil.GetInstance();

        /// <summary>
        /// Role names (RFC 2142 and common system senders) that nobody may take through self sign-up,
        /// because mail for them belongs to the domain's owner. An admin can still create them in Master Settings.
        /// </summary>
        public static readonly IReadOnlySet<string> ReservedUserNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "postmaster", "abuse", "hostmaster", "webmaster", "mailer-daemon", "noreply", "no-reply", "root"
        };

        private const string ReservedNameError = "That user name is reserved. Try another.";

        private readonly AccountRepository _accounts;
        private readonly IOptionsMonitor<AdminOptions> _admins;
        private readonly ILogger<AccountService> _logger;

        public AccountService(AccountRepository accounts, IOptionsMonitor<AdminOptions> admins, ILogger<AccountService> logger)
        {
            _accounts = accounts;
            _admins = admins;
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
                var upgraded = PasswordHasher.Hash(password);
                await _accounts.UpdatePasswordAsync(user.mailuserid, upgraded, PasswordHasher.ModernSaltMarker, ct);

                // Keep the returned user in step with the database, so the sign-in cookie gets the new session stamp.
                user.passwordhash = upgraded;
                user.salt = PasswordHasher.ModernSaltMarker;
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

            var userName = model.UserName.Trim().ToLowerInvariant();
            if (ReservedUserNames.Contains(userName))
            {
                return new RegisterResult(false, ReservedNameError, null);
            }

            var email = $"{userName}@{domain}";
            if (email.Length > 100)
            {
                return new RegisterResult(false, "That email address is too long.", null);
            }

            if (await IsClaimedAdminAddressAsync(email, ct))
            {
                return new RegisterResult(false, ReservedNameError, null);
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
        /// An address listed in Admin:Emails gets Master Settings as soon as a mailbox exists for it. Self sign-up of
        /// such an address is allowed only to create the very first admin mailbox; after that, admins add mailboxes.
        /// </summary>
        private async Task<bool> IsClaimedAdminAddressAsync(string email, CancellationToken ct)
        {
            var admins = _admins.CurrentValue;
            if (!admins.IsAdmin(email))
            {
                return false;
            }

            var listed = admins.Emails
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();
            return await _accounts.AnyMailboxExistsAsync(listed, ct);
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
