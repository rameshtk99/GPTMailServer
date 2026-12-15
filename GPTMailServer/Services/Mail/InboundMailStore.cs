using GPTMailServer.Data;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Smtp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Mail
{
    /// <summary>
    /// Puts accepted mail into local mailboxes: the raw message and its attachments go to disk,
    /// and one Inbox row per recipient goes to the database, all or nothing.
    /// </summary>
    public class InboundMailStore : IInboundMailHandler
    {
        private static readonly string[] RoleMailboxes = { "postmaster", "abuse" };

        static InboundMailStore()
        {
            // Needed before parsing so headers and bodies in legacy charsets (windows-1252, Shift_JIS, ...) decode correctly.
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        }

        private readonly MailDbContext _db;
        private readonly AccountRepository _accounts;
        private readonly LocalDomainService _domains;
        private readonly AttachmentStore _files;
        private readonly SmtpOptions _smtp;
        private readonly ILogger<InboundMailStore> _logger;

        public InboundMailStore(
            MailDbContext db,
            AccountRepository accounts,
            LocalDomainService domains,
            AttachmentStore files,
            IOptions<SmtpOptions> smtp,
            ILogger<InboundMailStore> logger)
        {
            _db = db;
            _accounts = accounts;
            _domains = domains;
            _files = files;
            _smtp = smtp.Value;
            _logger = logger;
        }

        public async Task<RecipientCheck> CheckRecipientAsync(string address, CancellationToken cancellationToken)
        {
            var domain = LocalDomainService.DomainOf(address);
            if (domain.Length == 0 || !await _domains.IsLocalAsync(domain, cancellationToken))
            {
                return RecipientCheck.NotLocalDomain;
            }

            return await ResolveMailboxAsync(address, cancellationToken) != null
                ? RecipientCheck.Accept
                : RecipientCheck.UnknownUser;
        }

        public async Task<DeliveryOutcome> DeliverAsync(SmtpEnvelope envelope, byte[] rawMessage, CancellationToken cancellationToken)
        {
            var spam = envelope.Spf == SpfResult.Fail;
            var stored = await DeliverToLocalAsync(envelope.Recipients, rawMessage, envelope.MailFrom, spam, cancellationToken);
            return stored.Delivered.Count > 0 || stored.Unknown.Count == 0 ? DeliveryOutcome.Accepted : DeliveryOutcome.Rejected;
        }

        /// <summary>Stores a message for the given local addresses. Used by the SMTP server, the API and local sends.</summary>
        public async Task<LocalDeliveryResult> DeliverToLocalAsync(
            IEnumerable<string> recipients, byte[] rawMessage, string mailFrom, bool spam, CancellationToken ct)
        {
            var result = new LocalDeliveryResult();
            var users = new Dictionary<long, MailUser>();
            foreach (var address in recipients.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var user = await ResolveMailboxAsync(address, ct);
                if (user == null)
                {
                    result.Unknown.Add(address);
                    continue;
                }

                result.Delivered.Add(address);
                users[user.mailuserid] = user;
            }

            if (users.Count == 0)
            {
                return result;
            }

            MimeMessage message;
            using (var ms = new MemoryStream(rawMessage, writable: false))
            {
                message = await MimeMessage.LoadAsync(ms, ct);
            }

            var read = MessageReader.Read(message, mailFrom, _smtp.Domain);
            var createdDirectories = new List<string>();
            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await _db.Database.BeginTransactionAsync(ct);
                    foreach (var user in users.Values)
                    {
                        var exists = await _db.Inboxes.AnyAsync(i => i.mailuserid == user.mailuserid && i.messageid == read.MessageId, ct);
                        if (exists)
                        {
                            // Same message delivered twice (for example a retry after a lost reply): keep one copy.
                            continue;
                        }

                        var directory = _files.CreateMessageDirectory(MailFolder.Inbox, user.mailuserid);
                        createdDirectories.Add(directory);
                        var raw = await _files.SaveBytesAsync(directory, "message.eml", rawMessage, ct);

                        var inbox = new Inbox
                        {
                            mailuserid = user.mailuserid,
                            senderemail = read.FromAddress,
                            sendername = read.FromName,
                            subject = read.Subject,
                            body = read.TextBody,
                            htmlbody = read.HtmlBody,
                            rawpath = raw.FullPath,
                            receivedat = DateTime.UtcNow,
                            messageid = read.MessageId,
                            inreplyto = read.InReplyTo,
                            threadid = read.ThreadId,
                            headers = read.Headers,
                            isspam = spam,
                            hasattachments = read.Attachments.Any(a => !a.IsInline)
                        };

                        foreach (var attachment in read.Attachments)
                        {
                            await using var buffer = new MemoryStream();
                            await attachment.WriteContentAsync(buffer, ct);
                            buffer.Position = 0;
                            var file = await _files.SaveAsync(directory, attachment.FileName, buffer, ct);
                            inbox.attachments.Add(new InboxAttachment
                            {
                                filename = attachment.FileName,
                                filepath = file.FullPath,
                                filesize = file.Size,
                                contenttype = Limit(attachment.ContentType, 100),
                                hashsha256 = file.Sha256,
                                isinline = attachment.IsInline,
                                contentid = attachment.ContentId == null ? null : Limit(attachment.ContentId, 255),
                                createdat = DateTime.UtcNow
                            });
                        }

                        _db.Inboxes.Add(inbox);
                    }

                    await _db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                });
            }
            catch
            {
                _db.ChangeTracker.Clear();
                foreach (var directory in createdDirectories)
                {
                    _files.TryDeleteDirectory(MailFolder.Inbox, directory);
                }

                throw;
            }

            _logger.LogInformation("Stored message for {Count} local mailbox(es)", users.Count);
            return result;
        }

        /// <summary>
        /// Finds the mailbox for an address. postmaster@ and abuse@ go to the domain's own postmaster mailbox
        /// (Master Settings), or to SMTP:DefaultSenderId when the domain has none.
        /// </summary>
        public async Task<MailUser?> ResolveMailboxAsync(string address, CancellationToken ct)
        {
            var user = await _accounts.FindActiveByEmailAsync(address, ct);
            if (user != null)
            {
                return user;
            }

            var at = address.LastIndexOf('@');
            var local = at > 0 ? address[..at] : address;
            if (RoleMailboxes.Contains(local, StringComparer.OrdinalIgnoreCase))
            {
                var rules = await _accounts.GetSignUpRulesAsync(LocalDomainService.DomainOf(address), ct);
                if (!string.IsNullOrWhiteSpace(rules?.PostmasterAddress))
                {
                    var postmaster = await _accounts.FindActiveByEmailAsync(rules.PostmasterAddress, ct);
                    if (postmaster != null)
                    {
                        return postmaster;
                    }
                }

                if (!string.IsNullOrWhiteSpace(_smtp.DefaultSenderId))
                {
                    return await _accounts.FindActiveByEmailAsync(_smtp.DefaultSenderId, ct);
                }
            }

            return null;
        }

        private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];
    }

    public sealed class LocalDeliveryResult
    {
        public List<string> Delivered { get; } = new();
        public List<string> Unknown { get; } = new();
    }

    /// <summary>Lets the long-lived SMTP server use the scoped mailbox store, one scope per call.</summary>
    public sealed class ScopedInboundMailHandler : IInboundMailHandler
    {
        private readonly IServiceScopeFactory _scopes;

        public ScopedInboundMailHandler(IServiceScopeFactory scopes)
        {
            _scopes = scopes;
        }

        public async Task<RecipientCheck> CheckRecipientAsync(string address, CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<InboundMailStore>().CheckRecipientAsync(address, cancellationToken);
        }

        public async Task<DeliveryOutcome> DeliverAsync(SmtpEnvelope envelope, byte[] rawMessage, CancellationToken cancellationToken)
        {
            await using var scope = _scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<InboundMailStore>().DeliverAsync(envelope, rawMessage, cancellationToken);
        }
    }
}
