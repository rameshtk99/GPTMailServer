using GPTMailServer.Models.ViewModel;
using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Data.Repositories
{
    /// <summary>Reads and writes clients, domains, mailboxes, API keys and the audit log for Master Settings.</summary>
    public class MasterSettingsRepository
    {
        private readonly MailDbContext _db;

        public MasterSettingsRepository(MailDbContext db)
        {
            _db = db;
        }

        public MailDbContext Db => _db;

        // ---------- clients ----------

        public Task<List<ClientRow>> ListClientsAsync(CancellationToken ct = default)
        {
            return _db.Clients.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new ClientRow(
                    c.ClientId, c.Name, c.ContactPerson, c.Phone, c.Email, c.IsActive,
                    c.Domains.Count(d => !d.IsDelete),
                    _db.MailUsers.Count(u => !u.isdelete && u.Domain!.ClientId == c.ClientId)))
                .ToListAsync(ct);
        }

        public Task<Client?> FindClientAsync(long clientId, CancellationToken ct = default) =>
            _db.Clients.FirstOrDefaultAsync(c => c.ClientId == clientId, ct);

        public Task<bool> ClientNameTakenAsync(string name, long exceptClientId, CancellationToken ct = default)
        {
            var lowered = name.ToLower();
            return _db.Clients.AnyAsync(c => c.ClientId != exceptClientId && c.Name.ToLower() == lowered, ct);
        }

        // ---------- domains ----------

        public Task<List<DomainRow>> ListDomainsAsync(long? clientId, CancellationToken ct = default)
        {
            var query = _db.DomainLists.AsNoTracking().Where(d => !d.IsDelete);
            if (clientId.HasValue)
            {
                query = query.Where(d => d.ClientId == clientId.Value);
            }

            return query
                .OrderBy(d => d.DomainName)
                .Select(d => new DomainRow(
                    d.DomainListId, d.DomainName, d.ClientId, d.Client!.Name, d.IsActive, d.Client.IsActive,
                    d.DkimPrivateKeyProtected != null, d.AllowSignUp,
                    _db.MailUsers.Count(u => u.domainlistid == d.DomainListId && !u.isdelete),
                    d.MaxUsers, d.CreatedAt))
                .ToListAsync(ct);
        }

        public Task<DomainList?> FindDomainAsync(long domainId, CancellationToken ct = default) =>
            _db.DomainLists.Include(d => d.Client).FirstOrDefaultAsync(d => d.DomainListId == domainId && !d.IsDelete, ct);

        public Task<bool> DomainExistsAsync(string domainName, CancellationToken ct = default) =>
            _db.DomainLists.AnyAsync(d => d.DomainName == domainName, ct);

        // ---------- mailboxes ----------

        public Task<List<MailboxRow>> ListMailboxesAsync(long domainId, CancellationToken ct = default)
        {
            return _db.MailUsers.AsNoTracking()
                .Where(u => u.domainlistid == domainId && !u.isdelete)
                .OrderBy(u => u.emailaddress)
                .Select(u => new MailboxRow(u.mailuserid, u.fullname, u.emailaddress, u.isactive, u.createdat))
                .ToListAsync(ct);
        }

        public Task<int> CountMailboxesAsync(long domainId, CancellationToken ct = default) =>
            _db.MailUsers.CountAsync(u => u.domainlistid == domainId && !u.isdelete, ct);

        public Task<MailUser?> FindMailboxAsync(long domainId, long mailUserId, CancellationToken ct = default) =>
            _db.MailUsers.FirstOrDefaultAsync(u => u.mailuserid == mailUserId && u.domainlistid == domainId && !u.isdelete, ct);

        public Task<bool> MailboxExistsAsync(string email, CancellationToken ct = default) =>
            _db.MailUsers.AnyAsync(u => u.emailaddress == email, ct);

        public Task<bool> IsActiveMailboxOfDomainAsync(string email, long domainId, CancellationToken ct = default) =>
            _db.MailUsers.AnyAsync(u => u.emailaddress == email && u.domainlistid == domainId && u.isactive && !u.isdelete, ct);

        // ---------- API keys ----------

        public Task<List<ApiKeyRow>> ListApiKeysAsync(long clientId, CancellationToken ct = default)
        {
            return _db.ClientApiKeys.AsNoTracking()
                .Where(k => k.ClientId == clientId)
                .OrderByDescending(k => k.CreatedAt)
                .Select(k => new ApiKeyRow(k.ClientApiKeyId, k.Name, k.KeyPrefix, k.CreatedAt, k.LastUsedAt, k.IsRevoked))
                .ToListAsync(ct);
        }

        public Task<ClientApiKey?> FindApiKeyAsync(long clientId, long apiKeyId, CancellationToken ct = default) =>
            _db.ClientApiKeys.FirstOrDefaultAsync(k => k.ClientApiKeyId == apiKeyId && k.ClientId == clientId, ct);

        /// <summary>The client an API key belongs to, when the key is valid and the client is switched on.</summary>
        public async Task<long?> FindClientForApiKeyAsync(string keyHash, CancellationToken ct = default)
        {
            var key = await _db.ClientApiKeys
                .Where(k => k.KeyHash == keyHash && !k.IsRevoked && k.Client!.IsActive)
                .Select(k => new { k.ClientApiKeyId, k.ClientId, k.LastUsedAt })
                .FirstOrDefaultAsync(ct);
            if (key == null)
            {
                return null;
            }

            // Record use at most once a minute per key, so busy senders don't write on every call.
            var now = DateTime.UtcNow;
            if (key.LastUsedAt == null || now - key.LastUsedAt.Value > TimeSpan.FromMinutes(1))
            {
                await _db.ClientApiKeys.Where(k => k.ClientApiKeyId == key.ClientApiKeyId)
                    .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now), ct);
            }

            return key.ClientId;
        }

        /// <summary>True when the domain is hosted for this client and switched on.</summary>
        public Task<bool> ClientOwnsActiveDomainAsync(long clientId, string domainName, CancellationToken ct = default) =>
            _db.DomainLists.AnyAsync(d => d.ClientId == clientId && d.DomainName == domainName && d.IsActive && !d.IsDelete, ct);

        // ---------- audit ----------

        public void AddAudit(AuditLog entry) => _db.AuditLogs.Add(entry);

        public Task<List<AuditRow>> ListAuditAsync(int take, CancellationToken ct = default)
        {
            return _db.AuditLogs.AsNoTracking()
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.AuditLogId)
                .Take(take)
                .Select(a => new AuditRow(a.CreatedAt, a.ActorEmail, a.Action, a.Entity, a.EntityKey, a.Details, a.IpAddress))
                .ToListAsync(ct);
        }

        public Task SaveAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
    }
}
