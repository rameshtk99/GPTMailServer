using GPTMailServer.Data;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Smtp;
using GPTMailServer.Text;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Mail
{
    public sealed class OutgoingAttachment
    {
        public required string FileName { get; init; }
        public string ContentType { get; init; } = "application/octet-stream";
        public required Func<CancellationToken, Task<Stream>> OpenAsync { get; init; }
    }

    public sealed class OutgoingMail
    {
        /// <summary>The registered sender, when there is one. A copy is kept in that user's Sent folder.</summary>
        public long? SenderUserId { get; init; }
        public required MailboxAddress From { get; init; }
        public List<MailboxAddress> To { get; init; } = new();
        public List<MailboxAddress> Cc { get; init; } = new();
        public List<MailboxAddress> Bcc { get; init; } = new();
        public string? Subject { get; init; }
        public string? HtmlBody { get; init; }
        public string? TextBody { get; init; }
        public string? InReplyTo { get; init; }
        public List<OutgoingAttachment> Attachments { get; init; } = new();
    }

    public sealed class SendResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public long? SentBoxId { get; init; }
        public string? MessageId { get; init; }
        public IReadOnlyList<string> DeliveredLocally { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Queued { get; init; } = Array.Empty<string>();

        public static SendResult Fail(string error) => new() { Success = false, Error = error };
    }

    /// <summary>
    /// Sends mail with the built-in server only: local recipients get the message in their inbox straight away,
    /// and other recipients go into the delivery queue that OutboundDeliveryWorker sends directly to their mail servers.
    /// </summary>
    public class OutgoingMailService
    {
        public const int MaxSubjectLength = 500;

        private readonly MailDbContext _db;
        private readonly OutboundQueueRepository _queue;
        private readonly InboundMailStore _local;
        private readonly LocalDomainService _domains;
        private readonly AttachmentStore _files;
        private readonly DkimSigningService _dkim;
        private readonly SmtpOptions _smtp;
        private readonly ILogger<OutgoingMailService> _logger;

        public OutgoingMailService(
            MailDbContext db,
            OutboundQueueRepository queue,
            InboundMailStore local,
            LocalDomainService domains,
            AttachmentStore files,
            DkimSigningService dkim,
            IOptions<SmtpOptions> smtp,
            ILogger<OutgoingMailService> logger)
        {
            _db = db;
            _queue = queue;
            _local = local;
            _domains = domains;
            _files = files;
            _dkim = dkim;
            _smtp = smtp.Value;
            _logger = logger;
        }

        public async Task<SendResult> SendAsync(OutgoingMail mail, CancellationToken ct = default)
        {
            var validation = await ValidateAsync(mail, ct);
            if (validation != null)
            {
                return SendResult.Fail(validation);
            }

            var html = string.IsNullOrWhiteSpace(mail.HtmlBody) ? null : mail.HtmlBody;
            var text = !string.IsNullOrWhiteSpace(mail.TextBody) ? mail.TextBody! : HtmlText.ToPlainText(html);
            var messageDomain = LocalDomainService.DomainOf(mail.From.Address);
            var messageId = MimeUtils.GenerateMessageId(string.IsNullOrEmpty(messageDomain) ? _smtp.Domain : messageDomain);

            // Keep the files with the Sent copy (or in a scratch folder for API mail without a sender mailbox).
            string? sentDirectory = null;
            var savedFiles = new List<(StoredFile File, string ContentType)>();
            try
            {
                if (mail.Attachments.Count > 0)
                {
                    sentDirectory = _files.CreateMessageDirectory(MailFolder.Sent, mail.SenderUserId ?? 0);
                    foreach (var attachment in mail.Attachments)
                    {
                        await using var source = await attachment.OpenAsync(ct);
                        var stored = await _files.SaveAsync(sentDirectory, attachment.FileName, source, ct);
                        savedFiles.Add((stored, string.IsNullOrWhiteSpace(attachment.ContentType) ? "application/octet-stream" : attachment.ContentType));
                    }
                }

                var message = await BuildMessageAsync(mail, messageId, text, html, savedFiles, ct);
                message.Prepare(EncodingConstraint.SevenBit);
                _dkim.Sign(message);

                byte[] raw;
                await using (var ms = new MemoryStream())
                {
                    await message.WriteToAsync(ms, ct);
                    raw = ms.ToArray();
                }

                var all = mail.To.Concat(mail.Cc).Concat(mail.Bcc)
                    .GroupBy(a => a.Address, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First().Address)
                    .ToList();

                var local = new List<string>();
                var remote = new List<string>();
                foreach (var address in all)
                {
                    if (await _domains.IsLocalAsync(LocalDomainService.DomainOf(address), ct))
                    {
                        local.Add(address);
                    }
                    else
                    {
                        remote.Add(address);
                    }
                }

                SentBox? sent = null;
                await using (var transaction = await _db.Database.BeginTransactionAsync(ct))
                {
                    if (mail.SenderUserId.HasValue)
                    {
                        sent = BuildSentCopy(mail, messageId, text, html, savedFiles, local, remote);
                        _db.SentBoxs.Add(sent);
                        await _db.SaveChangesAsync(ct);
                    }

                    if (remote.Count > 0)
                    {
                        _queue.Add(NewQueueEntry(sent?.sentboxid, mail.From.Address, raw, remote));
                        await _db.SaveChangesAsync(ct);
                    }

                    await transaction.CommitAsync(ct);
                }

                var delivered = new List<string>();
                if (local.Count > 0)
                {
                    try
                    {
                        var result = await _local.DeliverToLocalAsync(local, raw, mail.From.Address, spam: false, ct);
                        delivered.AddRange(result.Delivered);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Not lost: the delivery worker retries local recipients from the queue.
                        _logger.LogError(ex, "Local delivery failed; queued for retry");
                        _db.ChangeTracker.Clear();
                        _queue.Add(NewQueueEntry(sent?.sentboxid, mail.From.Address, raw, local));
                        await _db.SaveChangesAsync(ct);
                    }
                }

                _db.ChangeTracker.Clear();
                return new SendResult
                {
                    Success = true,
                    SentBoxId = sent?.sentboxid,
                    MessageId = messageId,
                    DeliveredLocally = delivered,
                    Queued = remote
                };
            }
            catch
            {
                _db.ChangeTracker.Clear();
                if (sentDirectory != null)
                {
                    _files.TryDeleteDirectory(MailFolder.Sent, sentDirectory);
                }

                throw;
            }
        }

        private async Task<string?> ValidateAsync(OutgoingMail mail, CancellationToken ct)
        {
            if (!SmtpSession.IsValidMailbox(mail.From.Address))
            {
                return "The sender address is not valid.";
            }

            if (!await _domains.IsLocalAsync(LocalDomainService.DomainOf(mail.From.Address), ct))
            {
                return "Mail can only be sent from this server's own domains.";
            }

            var all = mail.To.Concat(mail.Cc).Concat(mail.Bcc).ToList();
            if (all.Count == 0)
            {
                return "Add at least one recipient.";
            }

            if (all.Count > Math.Max(1, _smtp.MaxRecipientsPerMessage))
            {
                return $"A message can have at most {_smtp.MaxRecipientsPerMessage} recipients.";
            }

            var invalid = all.FirstOrDefault(a => !SmtpSession.IsValidMailbox(a.Address));
            if (invalid != null)
            {
                return $"\"{invalid.Address}\" is not a valid email address.";
            }

            if (string.IsNullOrWhiteSpace(mail.Subject) && string.IsNullOrWhiteSpace(mail.HtmlBody)
                && string.IsNullOrWhiteSpace(mail.TextBody) && mail.Attachments.Count == 0)
            {
                return "Blank Data can not be sent. Subject or Body message required.";
            }

            if ((mail.Subject?.Length ?? 0) > MaxSubjectLength)
            {
                return $"The subject can be at most {MaxSubjectLength} characters.";
            }

            foreach (var recipient in all)
            {
                var domain = LocalDomainService.DomainOf(recipient.Address);
                if (await _domains.IsLocalAsync(domain, ct) && await _local.ResolveMailboxAsync(recipient.Address, ct) == null)
                {
                    return $"There is no mailbox called {recipient.Address} on this server.";
                }
            }

            return null;
        }

        private async Task<MimeMessage> BuildMessageAsync(
            OutgoingMail mail, string messageId, string text, string? html,
            List<(StoredFile File, string ContentType)> files, CancellationToken ct)
        {
            var message = new MimeMessage
            {
                MessageId = messageId,
                Date = DateTimeOffset.UtcNow,
                Subject = mail.Subject ?? string.Empty
            };
            message.From.Add(mail.From);
            message.To.AddRange(mail.To);
            message.Cc.AddRange(mail.Cc);
            // Bcc recipients are only in the envelope; the header is never written.

            if (!string.IsNullOrWhiteSpace(mail.InReplyTo))
            {
                message.InReplyTo = mail.InReplyTo;
                message.References.Add(mail.InReplyTo);
            }

            var builder = new BodyBuilder { TextBody = text };
            if (html != null)
            {
                builder.HtmlBody = html;
            }

            foreach (var (file, contentType) in files)
            {
                var bytes = await File.ReadAllBytesAsync(file.FullPath, ct);
                builder.Attachments.Add(file.FileName, bytes, ContentType.TryParse(contentType, out var parsed) ? parsed : new ContentType("application", "octet-stream"));
            }

            message.Body = builder.ToMessageBody();
            return message;
        }

        private static SentBox BuildSentCopy(
            OutgoingMail mail, string messageId, string text, string? html,
            List<(StoredFile File, string ContentType)> files, List<string> local, List<string> remote)
        {
            string StatusFor(string address) =>
                remote.Contains(address, StringComparer.OrdinalIgnoreCase) ? "queued" : "delivered";

            var sent = new SentBox
            {
                mailuserid = mail.SenderUserId!.Value,
                subject = mail.Subject ?? string.Empty,
                body = text,
                htmlbody = html,
                sentat = DateTime.UtcNow,
                messageid = messageId,
                inreplyto = mail.InReplyTo,
                threadid = mail.InReplyTo ?? messageId,
                hasattachments = files.Count > 0,
                deliverystatus = remote.Count > 0 ? "sending" : "sent",
                headers = new Dictionary<string, string>
                {
                    ["From"] = mail.From.ToString(),
                    ["To"] = string.Join(", ", mail.To.Select(a => a.ToString())),
                    ["Cc"] = string.Join(", ", mail.Cc.Select(a => a.ToString())),
                    ["Subject"] = mail.Subject ?? string.Empty,
                    ["Message-ID"] = messageId
                }
            };

            void AddRecipients(IEnumerable<MailboxAddress> addresses, string type)
            {
                foreach (var address in addresses)
                {
                    sent.Recipients.Add(new SentBoxRecipient
                    {
                        email = address.Address,
                        name = string.IsNullOrWhiteSpace(address.Name) ? null : address.Name,
                        type = type,
                        deliverystatus = StatusFor(address.Address)
                    });
                }
            }

            AddRecipients(mail.To, "to");
            AddRecipients(mail.Cc, "cc");
            AddRecipients(mail.Bcc, "bcc");

            foreach (var (file, contentType) in files)
            {
                sent.Attachments.Add(new SentBoxAttachment
                {
                    filename = file.FileName,
                    filepath = file.FullPath,
                    filesize = file.Size,
                    contenttype = contentType.Length > 100 ? contentType[..100] : contentType,
                    hashsha256 = file.Sha256,
                    createdat = DateTime.UtcNow
                });
            }

            return sent;
        }

        private static OutboundMessage NewQueueEntry(long? sentBoxId, string mailFrom, byte[] raw, IEnumerable<string> recipients)
        {
            var entry = new OutboundMessage
            {
                sentboxid = sentBoxId,
                mailfrom = mailFrom,
                rawmessage = raw,
                createdat = DateTime.UtcNow
            };

            foreach (var address in recipients)
            {
                entry.Recipients.Add(new OutboundRecipient
                {
                    address = address,
                    domain = LocalDomainService.DomainOf(address),
                    status = OutboundStatus.Pending,
                    nextattemptat = DateTime.UtcNow
                });
            }

            return entry;
        }
    }
}
