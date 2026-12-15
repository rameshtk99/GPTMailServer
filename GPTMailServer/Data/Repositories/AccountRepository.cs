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

        /// <summary>Finds an active user by email address, ignoring case.</summary>
        public Task<MailUser?> FindActiveByEmailAsync(string email, CancellationToken ct = default)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return _db.MailUsers
                .FirstOrDefaultAsync(u => u.emailaddress.ToLower() == normalized && u.isactive && !u.isdelete, ct);
        }

        public Task<MailUser?> FindByIdAsync(long userId, CancellationToken ct = default)
        {
            return _db.MailUsers.FirstOrDefaultAsync(u => u.mailuserid == userId && u.isactive && !u.isdelete, ct);
        }

        public Task<bool> EmailExistsAsync(string email, CancellationToken ct = default)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return _db.MailUsers.AnyAsync(u => u.emailaddress.ToLower() == normalized, ct);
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
