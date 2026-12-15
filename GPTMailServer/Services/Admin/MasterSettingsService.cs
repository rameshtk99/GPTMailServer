using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Infrastructure;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Admin
{
    /// <summary>The admin who makes a change, for the audit log and for the "don't lock yourself out" checks.</summary>
    public sealed record AdminActor(string Email, string? IpAddress);

    public sealed record AdminResult(bool Success, string? Error = null, long Id = 0, string? Secret = null)
    {
        public static AdminResult Ok(long id = 0, string? secret = null) => new(true, null, id, secret);
        public static AdminResult Fail(string error) => new(false, error);
    }

    /// <summary>
    /// Business rules for Master Settings: clients, their domains (with DKIM keys), mailboxes and API keys.
    /// Every change is written to the audit log, and caches are cleared so changes apply without a restart.
    /// </summary>
    public class MasterSettingsService
    {
        public const string ApiKeyPrefix = "gpm_";

        private static readonly Regex DomainPattern = new(
            "^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{1,59})$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private readonly MasterSettingsRepository _repo;
        private readonly DkimKeyService _keys;
        private readonly DkimSigningService _dkim;
        private readonly LocalDomainService _domains;
        private readonly IMemoryCache _cache;
        private readonly ILogger<MasterSettingsService> _logger;

        public MasterSettingsService(
            MasterSettingsRepository repo,
            DkimKeyService keys,
            DkimSigningService dkim,
            LocalDomainService domains,
            IMemoryCache cache,
            ILogger<MasterSettingsService> logger)
        {
            _cache = cache;
            _repo = repo;
            _keys = keys;
            _dkim = dkim;
            _domains = domains;
            _logger = logger;
        }

        // ---------- clients ----------

        public Task<List<ClientRow>> ListClientsAsync(CancellationToken ct = default) => _repo.ListClientsAsync(ct);

        public async Task<ClientPageViewModel?> GetClientPageAsync(long clientId, CancellationToken ct = default)
        {
            var client = await _repo.FindClientAsync(clientId, ct);
            if (client == null)
            {
                return null;
            }

            return new ClientPageViewModel
            {
                Form = new ClientForm
                {
                    ClientId = client.ClientId,
                    Name = client.Name,
                    ContactPerson = client.ContactPerson,
                    Phone = client.Phone,
                    Email = client.Email,
                    Address = client.Address,
                    Notes = client.Notes
                },
                IsActive = client.IsActive,
                Domains = await _repo.ListDomainsAsync(clientId, ct),
                ApiKeys = await _repo.ListApiKeysAsync(clientId, ct)
            };
        }

        public async Task<AdminResult> SaveClientAsync(ClientForm form, AdminActor actor, CancellationToken ct = default)
        {
            var name = Clean(form.Name)!;
            if (name.Length < 2)
            {
                return AdminResult.Fail("Enter the client's name.");
            }

            if (await _repo.ClientNameTakenAsync(name, form.ClientId, ct))
            {
                return AdminResult.Fail("Another client already has that name.");
            }

            Client? client;
            if (form.ClientId == 0)
            {
                client = new Client { Name = name };
                _repo.Db.Clients.Add(client);
            }
            else
            {
                client = await _repo.FindClientAsync(form.ClientId, ct);
                if (client == null)
                {
                    return AdminResult.Fail("That client no longer exists.");
                }
            }

            client.Name = name;
            client.ContactPerson = Clean(form.ContactPerson);
            client.Phone = Clean(form.Phone);
            client.Email = Clean(form.Email)?.ToLowerInvariant();
            client.Address = Clean(form.Address);
            client.Notes = Clean(form.Notes);
            client.UpdatedAt = DateTime.UtcNow;

            Audit(actor, form.ClientId == 0 ? "create" : "update", "client", name, null);
            try
            {
                await _repo.SaveAsync(ct);
            }
            catch (DbUpdateException)
            {
                return AdminResult.Fail("Another client already has that name.");
            }

            return AdminResult.Ok(client.ClientId);
        }

        public async Task<AdminResult> SetClientActiveAsync(long clientId, bool active, AdminActor actor, CancellationToken ct = default)
        {
            var client = await _repo.FindClientAsync(clientId, ct);
            if (client == null)
            {
                return AdminResult.Fail("That client no longer exists.");
            }

            if (!active && await OwnsMailboxAsync(actor, d => d.ClientId == clientId, ct))
            {
                return AdminResult.Fail("Your own mailbox belongs to this client, so turning it off would lock you out.");
            }

            client.IsActive = active;
            client.UpdatedAt = DateTime.UtcNow;
            Audit(actor, active ? "turn on" : "turn off", "client", client.Name,
                active ? null : "All of this client's domains stop receiving mail and its users cannot sign in.");
            await _repo.SaveAsync(ct);
            await ForgetDomainsAsync(clientId, ct);
            return AdminResult.Ok(clientId);
        }

        // ---------- domains ----------

        public Task<List<DomainRow>> ListDomainsAsync(CancellationToken ct = default) => _repo.ListDomainsAsync(null, ct);

        public async Task<DomainPageViewModel?> GetDomainPageAsync(long domainId, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(domainId, ct);
            if (domain == null)
            {
                return null;
            }

            return new DomainPageViewModel
            {
                Form = new DomainForm
                {
                    DomainId = domain.DomainListId,
                    ClientId = domain.ClientId,
                    DomainName = domain.DomainName,
                    DkimSelector = domain.DkimSelector,
                    AllowSignUp = domain.AllowSignUp,
                    MaxUsers = domain.MaxUsers,
                    PostmasterAddress = domain.PostmasterAddress,
                    Notes = domain.Notes
                },
                IsActive = domain.IsActive,
                ClientName = domain.Client?.Name ?? string.Empty,
                ClientActive = domain.Client?.IsActive ?? false,
                Clients = await _repo.ListClientsAsync(ct),
                HasDkimKey = domain.DkimPrivateKeyProtected != null,
                DkimCreatedAt = domain.DkimCreatedAt,
                Mailboxes = await _repo.ListMailboxesAsync(domainId, ct),
                PublicKey = domain.DkimPublicKey
            };
        }

        /// <summary>Turns "ABC.com.np." or "नेपाल.com" into the stored form (lower case, punycode), or null if it is not a domain.</summary>
        public static string? NormalizeDomain(string? input)
        {
            var value = (input ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
            if (value.StartsWith("http://", StringComparison.Ordinal) || value.StartsWith("https://", StringComparison.Ordinal) || value.Contains('@') || value.Contains('/'))
            {
                return null;
            }

            try
            {
                value = new IdnMapping().GetAscii(value);
            }
            catch (ArgumentException)
            {
                return null;
            }

            return DomainPattern.IsMatch(value) ? value : null;
        }

        public async Task<AdminResult> CreateDomainAsync(DomainForm form, AdminActor actor, CancellationToken ct = default)
        {
            var name = NormalizeDomain(form.DomainName);
            if (name == null)
            {
                return AdminResult.Fail("Enter a domain name only, for example abc.com.np (no http:// or @).");
            }

            var client = await _repo.FindClientAsync(form.ClientId, ct);
            if (client == null)
            {
                return AdminResult.Fail("Choose the client.");
            }

            if (await _repo.DomainExistsAsync(name, ct))
            {
                return AdminResult.Fail($"{name} is already set up on this server.");
            }

            // A new domain starts with its own DKIM key, so the DNS records can be published straight away.
            var key = _keys.Generate();
            var domain = new DomainList
            {
                DomainName = name,
                ClientId = client.ClientId,
                DkimSelector = form.DkimSelector.Trim().ToLowerInvariant(),
                DkimPrivateKeyProtected = key.ProtectedPrivateKey,
                DkimPublicKey = key.PublicKey,
                DkimCreatedAt = DateTime.UtcNow,
                AllowSignUp = form.AllowSignUp,
                MaxUsers = form.MaxUsers,
                Notes = Clean(form.Notes),
                IsActive = true
            };
            _repo.Db.DomainLists.Add(domain);
            Audit(actor, "create", "domain", name, $"Client: {client.Name}. DKIM key created.");

            try
            {
                await _repo.SaveAsync(ct);
            }
            catch (DbUpdateException)
            {
                return AdminResult.Fail($"{name} is already set up on this server.");
            }

            Forget(name);
            return AdminResult.Ok(domain.DomainListId);
        }

        public async Task<AdminResult> UpdateDomainAsync(DomainForm form, AdminActor actor, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(form.DomainId, ct);
            if (domain == null)
            {
                return AdminResult.Fail("That domain no longer exists.");
            }

            var client = await _repo.FindClientAsync(form.ClientId, ct);
            if (client == null)
            {
                return AdminResult.Fail("Choose the client.");
            }

            var postmaster = Clean(form.PostmasterAddress)?.ToLowerInvariant();
            if (postmaster != null && !await _repo.IsActiveMailboxOfDomainAsync(postmaster, domain.DomainListId, ct))
            {
                return AdminResult.Fail($"The postmaster mailbox must be an active mailbox on {domain.DomainName}.");
            }

            if (form.MaxUsers is int max && max < await _repo.CountMailboxesAsync(domain.DomainListId, ct))
            {
                return AdminResult.Fail("The mailbox limit is lower than the number of mailboxes this domain already has.");
            }

            var changes = new List<string>();
            if (domain.ClientId != client.ClientId) changes.Add($"client {domain.Client?.Name} to {client.Name}");
            var selector = form.DkimSelector.Trim().ToLowerInvariant();
            if (domain.DkimSelector != selector) changes.Add($"DKIM selector {domain.DkimSelector} to {selector}");
            if (domain.AllowSignUp != form.AllowSignUp) changes.Add(form.AllowSignUp ? "sign-up on" : "sign-up off");
            if (domain.MaxUsers != form.MaxUsers) changes.Add($"mailbox limit {domain.MaxUsers?.ToString(CultureInfo.InvariantCulture) ?? "none"} to {form.MaxUsers?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
            if (domain.PostmasterAddress != postmaster) changes.Add($"postmaster {postmaster ?? "default"}");

            domain.ClientId = client.ClientId;
            domain.DkimSelector = selector;
            domain.AllowSignUp = form.AllowSignUp;
            domain.MaxUsers = form.MaxUsers;
            domain.PostmasterAddress = postmaster;
            domain.Notes = Clean(form.Notes);
            domain.UpdatedAt = DateTime.UtcNow;

            Audit(actor, "update", "domain", domain.DomainName, changes.Count == 0 ? "Notes or nothing changed." : string.Join("; ", changes));
            await _repo.SaveAsync(ct);
            Forget(domain.DomainName);
            return AdminResult.Ok(domain.DomainListId);
        }

        public async Task<AdminResult> SetDomainActiveAsync(long domainId, bool active, AdminActor actor, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(domainId, ct);
            if (domain == null)
            {
                return AdminResult.Fail("That domain no longer exists.");
            }

            if (!active && await OwnsMailboxAsync(actor, d => d.DomainListId == domainId, ct))
            {
                return AdminResult.Fail("Your own mailbox is on this domain, so turning it off would lock you out.");
            }

            domain.IsActive = active;
            domain.UpdatedAt = DateTime.UtcNow;
            Audit(actor, active ? "turn on" : "turn off", "domain", domain.DomainName,
                active ? null : "Mail for this domain is refused and its users cannot sign in.");
            await _repo.SaveAsync(ct);
            Forget(domain.DomainName);
            return AdminResult.Ok(domainId);
        }

        public async Task<AdminResult> GenerateDkimKeyAsync(long domainId, AdminActor actor, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(domainId, ct);
            if (domain == null)
            {
                return AdminResult.Fail("That domain no longer exists.");
            }

            var key = _keys.Generate();
            return await StoreKeyAsync(domain, key, "DKIM key created", actor, ct);
        }

        public async Task<AdminResult> ImportDkimKeyAsync(long domainId, string? pem, AdminActor actor, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(domainId, ct);
            if (domain == null)
            {
                return AdminResult.Fail("That domain no longer exists.");
            }

            if (string.IsNullOrWhiteSpace(pem) || pem.Length > 10_000 || !_keys.TryImport(pem, out var key, out var error))
            {
                return AdminResult.Fail(string.IsNullOrWhiteSpace(pem) ? "Paste the private key first." : "That is not an RSA private key in PEM form.");
            }

            return await StoreKeyAsync(domain, key!, "DKIM key imported", actor, ct);
        }

        private async Task<AdminResult> StoreKeyAsync(DomainList domain, DkimKeyPair key, string what, AdminActor actor, CancellationToken ct)
        {
            domain.DkimPrivateKeyProtected = key.ProtectedPrivateKey;
            domain.DkimPublicKey = key.PublicKey;
            domain.DkimCreatedAt = DateTime.UtcNow;
            domain.UpdatedAt = DateTime.UtcNow;
            Audit(actor, "dkim", "domain", domain.DomainName, what + ". The DNS record must be updated to the new key.");
            await _repo.SaveAsync(ct);
            Forget(domain.DomainName);
            return AdminResult.Ok(domain.DomainListId);
        }

        // ---------- mailboxes ----------

        public async Task<AdminResult> CreateMailboxAsync(long domainId, MailboxForm form, AdminActor actor, CancellationToken ct = default)
        {
            var domain = await _repo.FindDomainAsync(domainId, ct);
            if (domain == null)
            {
                return AdminResult.Fail("That domain no longer exists.");
            }

            var email = $"{form.UserName.Trim().ToLowerInvariant()}@{domain.DomainName}";
            if (email.Length > 254)
            {
                return AdminResult.Fail("That email address is too long.");
            }

            if (await _repo.MailboxExistsAsync(email, ct))
            {
                return AdminResult.Fail($"{email} already exists.");
            }

            if (domain.MaxUsers is int max && await _repo.CountMailboxesAsync(domainId, ct) >= max)
            {
                return AdminResult.Fail($"{domain.DomainName} already has its limit of {max} mailboxes. Raise the limit first.");
            }

            string? mobile = null;
            if (!string.IsNullOrWhiteSpace(form.MobileNo))
            {
                if (!AccountService.TryParseMobile(form.MobileNo, out var parsed))
                {
                    return AdminResult.Fail("Enter a valid mobile number, or leave it empty.");
                }

                mobile = parsed;
            }

            var user = new MailUser
            {
                fullname = form.FullName.Trim(),
                gender = 'O',
                mobileno = mobile,
                emailaddress = email,
                passwordhash = PasswordHasher.Hash(form.Password),
                salt = PasswordHasher.ModernSaltMarker,
                isactive = true,
                isdelete = false,
                domainlistid = domainId
            };
            _repo.Db.MailUsers.Add(user);
            Audit(actor, "create", "mailbox", email, null);

            try
            {
                await _repo.SaveAsync(ct);
            }
            catch (DbUpdateException)
            {
                return AdminResult.Fail($"{email} already exists.");
            }

            return AdminResult.Ok(user.mailuserid);
        }

        public async Task<AdminResult> ResetPasswordAsync(long domainId, long mailUserId, string newPassword, AdminActor actor, CancellationToken ct = default)
        {
            var user = await _repo.FindMailboxAsync(domainId, mailUserId, ct);
            if (user == null)
            {
                return AdminResult.Fail("That mailbox no longer exists.");
            }

            if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8 || newPassword.Length > 128)
            {
                return AdminResult.Fail("Use a password of 8 or more characters.");
            }

            user.passwordhash = PasswordHasher.Hash(newPassword);
            user.salt = PasswordHasher.ModernSaltMarker;
            Audit(actor, "reset password", "mailbox", user.emailaddress, null);
            await _repo.SaveAsync(ct);

            // Sessions signed in with the old password end on their next request.
            ActiveUserValidator.Forget(_cache, mailUserId);
            return AdminResult.Ok(mailUserId);
        }

        public async Task<AdminResult> SetMailboxActiveAsync(long domainId, long mailUserId, bool active, AdminActor actor, CancellationToken ct = default)
        {
            var user = await _repo.FindMailboxAsync(domainId, mailUserId, ct);
            if (user == null)
            {
                return AdminResult.Fail("That mailbox no longer exists.");
            }

            if (!active && string.Equals(user.emailaddress, actor.Email, StringComparison.OrdinalIgnoreCase))
            {
                return AdminResult.Fail("You can't turn off your own mailbox.");
            }

            user.isactive = active;
            Audit(actor, active ? "turn on" : "turn off", "mailbox", user.emailaddress, null);
            await _repo.SaveAsync(ct);
            return AdminResult.Ok(mailUserId);
        }

        // ---------- API keys ----------

        public async Task<AdminResult> CreateApiKeyAsync(long clientId, string? name, AdminActor actor, CancellationToken ct = default)
        {
            var client = await _repo.FindClientAsync(clientId, ct);
            if (client == null)
            {
                return AdminResult.Fail("That client no longer exists.");
            }

            var label = Clean(name);
            if (label == null || label.Length > 100)
            {
                return AdminResult.Fail("Give the key a name of up to 100 characters, for example the system that will use it.");
            }

            var secret = ApiKeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
            var key = new ClientApiKey
            {
                ClientId = clientId,
                Name = label,
                KeyPrefix = secret[..12],
                KeyHash = HashApiKey(secret)
            };
            _repo.Db.ClientApiKeys.Add(key);
            Audit(actor, "create", "api key", client.Name, $"Key \"{label}\" ({key.KeyPrefix}...)");
            await _repo.SaveAsync(ct);
            return AdminResult.Ok(key.ClientApiKeyId, secret);
        }

        public async Task<AdminResult> RevokeApiKeyAsync(long clientId, long apiKeyId, AdminActor actor, CancellationToken ct = default)
        {
            var key = await _repo.FindApiKeyAsync(clientId, apiKeyId, ct);
            if (key == null)
            {
                return AdminResult.Fail("That key no longer exists.");
            }

            key.IsRevoked = true;
            Audit(actor, "revoke", "api key", key.KeyPrefix + "...", $"Key \"{key.Name}\"");
            await _repo.SaveAsync(ct);
            return AdminResult.Ok(apiKeyId);
        }

        public static string HashApiKey(string key) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

        // ---------- activity ----------

        public Task<List<AuditRow>> ListActivityAsync(CancellationToken ct = default) => _repo.ListAuditAsync(300, ct);

        // ---------- helpers ----------

        private async Task<bool> OwnsMailboxAsync(AdminActor actor, System.Linq.Expressions.Expression<Func<DomainList, bool>> domainFilter, CancellationToken ct)
        {
            var email = actor.Email.Trim().ToLowerInvariant();
            return await _repo.Db.MailUsers
                .Where(u => u.emailaddress == email)
                .Select(u => u.Domain!)
                .Where(domainFilter)
                .AnyAsync(ct);
        }

        private async Task ForgetDomainsAsync(long clientId, CancellationToken ct)
        {
            foreach (var domain in await _repo.Db.DomainLists.Where(d => d.ClientId == clientId).Select(d => d.DomainName).ToListAsync(ct))
            {
                _dkim.Invalidate(domain);
            }

            _domains.Invalidate();
        }

        private void Forget(string domain)
        {
            _dkim.Invalidate(domain);
            _domains.Invalidate();
        }

        private void Audit(AdminActor actor, string action, string entity, string? key, string? details)
        {
            _repo.AddAudit(new AuditLog
            {
                ActorEmail = actor.Email,
                Action = action,
                Entity = entity,
                EntityKey = key,
                Details = details,
                IpAddress = actor.IpAddress
            });
            _logger.LogInformation("Master Settings: {Actor} {Action} {Entity} {Key}", actor.Email, action, entity, key);
        }

        private static string? Clean(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
