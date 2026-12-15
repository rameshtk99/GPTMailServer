using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data.Repositories
{
    /// <summary>What the sign-up page and the inbound store need to know about a hosted domain.</summary>
    public sealed record SignUpRules(long DomainId, bool AllowSignUp, int? MaxUsers, string? PostmasterAddress);

    public class AccountRepository
    {
        private readonly MailDbContext _db;

        public AccountRepository(MailDbContext db)
        {
            _db = db;
        }

        /// <summary>
        /// Finds an active user by email address, ignoring case. Addresses are stored in lower case, so the
        /// unique index is used. A user whose domain was switched off is treated as not found.
        /// </summary>
        public Task<MailUser?> FindActiveByEmailAsync(string email, CancellationToken ct = default)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return ActiveUsers().FirstOrDefaultAsync(u => u.emailaddress == normalized, ct);
        }

        public Task<MailUser?> FindByIdAsync(long userId, CancellationToken ct = default)
        {
            return ActiveUsers().FirstOrDefaultAsync(u => u.mailuserid == userId, ct);
        }

        public Task<bool> EmailExistsAsync(string email, CancellationToken ct = default)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return _db.MailUsers.AnyAsync(u => u.emailaddress == normalized, ct);
        }

        /// <summary>True when any of the given (lower-case) addresses already has a mailbox that was not deleted.</summary>
        public Task<bool> AnyMailboxExistsAsync(IReadOnlyCollection<string> emails, CancellationToken ct = default)
        {
            return emails.Count == 0
                ? Task.FromResult(false)
                : _db.MailUsers.AnyAsync(u => emails.Contains(u.emailaddress) && !u.isdelete, ct);
        }

        /// <summary>Returns the id of an active domain, or null when the server does not host it.</summary>
        public Task<long?> FindActiveDomainIdAsync(string domain, CancellationToken ct = default)
        {
            var normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();
            return ActiveDomains()
                .Where(d => d.DomainName == normalized)
                .Select(d => (long?)d.DomainListId)
                .FirstOrDefaultAsync(ct);
        }

        /// <summary>Sign-up rules of an active domain, or null when the server does not host it.</summary>
        public Task<SignUpRules?> GetSignUpRulesAsync(string domain, CancellationToken ct = default)
        {
            var normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();
            return ActiveDomains()
                .Where(d => d.DomainName == normalized)
                .Select(d => new SignUpRules(d.DomainListId, d.AllowSignUp, d.MaxUsers, d.PostmasterAddress))
                .FirstOrDefaultAsync(ct);
        }

        /// <summary>Mailboxes a domain has now (switched-off ones count; deleted ones do not).</summary>
        public Task<int> CountMailboxesAsync(long domainId, CancellationToken ct = default)
        {
            return _db.MailUsers.CountAsync(u => u.domainlistid == domainId && !u.isdelete, ct);
        }

        /// <summary>Domains offered on the public sign-up page.</summary>
        public Task<List<string>> GetSignUpDomainsAsync(CancellationToken ct = default)
        {
            return ActiveDomains()
                .Where(d => d.AllowSignUp)
                .OrderBy(d => d.DomainName)
                .Select(d => d.DomainName)
                .ToListAsync(ct);
        }

        /// <summary>A domain is in use only while both the domain and its client are switched on.</summary>
        private IQueryable<DomainList> ActiveDomains()
        {
            return _db.DomainLists.Where(d => d.IsActive && !d.IsDelete && d.Client!.IsActive);
        }

        private IQueryable<MailUser> ActiveUsers()
        {
            return _db.MailUsers.Where(u => u.isactive && !u.isdelete && u.Domain!.IsActive && !u.Domain.IsDelete && u.Domain.Client!.IsActive);
        }

        public async Task<MailUser> AddAsync(MailUser user, CancellationToken ct = default)
        {
            _db.MailUsers.Add(user);
            await _db.SaveChangesAsync(ct);
            return user;
        }

        public async Task UpdatePasswordAsync(long userId, string passwordHash, string salt, CancellationToken ct = default)
        {
            await _db.MailUsers
                .Where(u => u.mailuserid == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.passwordhash, passwordHash).SetProperty(u => u.salt, salt), ct);
        }

        public async Task<List<string>> GetActiveDomainsAsync(CancellationToken ct = default)
        {
            return await ActiveDomains()
                .OrderBy(d => d.DomainName)
                .Select(d => d.DomainName)
                .ToListAsync(ct);
        }
    }
}
