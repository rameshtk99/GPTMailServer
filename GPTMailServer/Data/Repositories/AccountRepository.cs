using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data.Repositories
{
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

        /// <summary>Returns the id of an active domain, or null when the server does not host it.</summary>
        public Task<long?> FindActiveDomainIdAsync(string domain, CancellationToken ct = default)
        {
            var normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();
            return _db.DomainLists
                .Where(d => d.DomainName == normalized && d.IsActive && !d.IsDelete)
                .Select(d => (long?)d.DomainListId)
                .FirstOrDefaultAsync(ct);
        }

        private IQueryable<MailUser> ActiveUsers()
        {
            return _db.MailUsers.Where(u => u.isactive && !u.isdelete && u.Domain!.IsActive && !u.Domain.IsDelete);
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
            return await _db.DomainLists
                .Where(d => d.IsActive && !d.IsDelete)
                .OrderBy(d => d.DomainName)
                .Select(d => d.DomainName)
                .ToListAsync(ct);
        }
    }
}
