using System.Text;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Mail;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Delivery
{
    /// <summary>
    /// Works through the delivery queue: sends each due message to the recipient's mail server,
    /// retries temporary failures on the Delivery:RetryScheduleMinutes schedule, and returns
    /// a "could not deliver" message to the sender's inbox when delivery finally fails.
    /// </summary>
    public sealed class OutboundDeliveryWorker : BackgroundService
    {
        private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(10);

        private readonly IServiceScopeFactory _scopes;
        private readonly DeliveryOptions _options;
        private readonly ILogger<OutboundDeliveryWorker> _logger;

        public OutboundDeliveryWorker(IServiceScopeFactory scopes, IOptions<DeliveryOptions> options, ILogger<OutboundDeliveryWorker> logger)
        {
            _scopes = scopes;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation("Outgoing delivery is turned off (Delivery:Enabled = false). Messages stay queued.");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                var worked = 0;
                try
                {
                    worked = await RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Delivery queue pass failed");
                }

                if (worked == 0)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds)), stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }

        /// <summary>Delivers one batch of due recipients and returns how many were handled.</summary>
        public async Task<int> RunOnceAsync(CancellationToken ct)
        {
            await using var scope = _scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var queue = services.GetRequiredService<OutboundQueueRepository>();
            var claimed = await queue.ClaimDueAsync(Math.Max(1, _options.BatchSize), LockFor, ct);
            if (claimed.Count == 0)
            {
                return 0;
            }

            var agent = services.GetRequiredService<IRemoteDeliveryAgent>();
            var domains = services.GetRequiredService<LocalDomainService>();
            var local = services.GetRequiredService<InboundMailStore>();
            var bounces = services.GetRequiredService<BounceService>();

            foreach (var group in claimed.GroupBy(r => (r.outboundmessageid, r.domain)))
            {
                var message = group.First().Message!;
                var recipients = group.ToList();
                IReadOnlyList<RecipientDeliveryResult> results;

                if (await domains.IsLocalAsync(group.Key.domain, ct))
                {
                    results = await DeliverLocallyAsync(local, message, recipients, ct);
                }
                else
                {
                    results = await agent.DeliverAsync(group.Key.domain, message.mailfrom,
                        recipients.Select(r => r.address).ToList(), message.rawmessage, ct);
                }

                foreach (var recipient in recipients)
                {
                    var result = results.FirstOrDefault(r => string.Equals(r.Address, recipient.address, StringComparison.OrdinalIgnoreCase))
                        ?? new RecipientDeliveryResult(recipient.address, RecipientDeliveryState.TemporaryFailure, "No result from delivery");
                    await RecordAsync(queue, bounces, recipient, message, result, ct);
                }
            }

            return claimed.Count;
        }

        private static async Task<IReadOnlyList<RecipientDeliveryResult>> DeliverLocallyAsync(
            InboundMailStore local, OutboundMessage message, List<OutboundRecipient> recipients, CancellationToken ct)
        {
            try
            {
                var result = await local.DeliverToLocalAsync(recipients.Select(r => r.address), message.rawmessage, message.mailfrom, spam: false, ct);
                return recipients.Select(r => result.Unknown.Contains(r.address, StringComparer.OrdinalIgnoreCase)
                        ? new RecipientDeliveryResult(r.address, RecipientDeliveryState.PermanentFailure, "No such mailbox on this server")
                        : new RecipientDeliveryResult(r.address, RecipientDeliveryState.Delivered, "Delivered to local mailbox"))
                    .ToList();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return recipients.Select(r => new RecipientDeliveryResult(r.address, RecipientDeliveryState.TemporaryFailure, "Local mailbox store failed: " + ex.Message)).ToList();
            }
        }

        private async Task RecordAsync(
            OutboundQueueRepository queue, BounceService bounces, OutboundRecipient recipient, OutboundMessage message,
            RecipientDeliveryResult result, CancellationToken ct)
        {
            switch (result.State)
            {
                case RecipientDeliveryState.Delivered:
                    await queue.MarkSentAsync(recipient, ct);
                    _logger.LogInformation("Delivered queued message {Id} to {Domain}", message.outboundmessageid, recipient.domain);
                    break;

                case RecipientDeliveryState.TemporaryFailure when recipient.attempts < _options.RetryScheduleMinutes.Length:
                    var delay = Math.Max(1, _options.RetryScheduleMinutes[recipient.attempts]);
                    await queue.MarkRetryAsync(recipient, result.Detail, DateTime.UtcNow.AddMinutes(delay), ct);
                    _logger.LogInformation("Delivery of message {Id} to {Domain} will be retried in {Minutes} min: {Detail}",
                        message.outboundmessageid, recipient.domain, delay, result.Detail);
                    break;

                default:
                    await queue.MarkFailedAsync(recipient, result.Detail, ct);
                    _logger.LogWarning("Delivery of message {Id} to {Domain} failed for good: {Detail}",
                        message.outboundmessageid, recipient.domain, result.Detail);
                    await bounces.NotifySenderAsync(message, recipient.address, result.Detail, ct);
                    break;
            }
        }
    }

    /// <summary>Puts a "message not delivered" notice in the sender's own inbox.</summary>
    public sealed class BounceService
    {
        private readonly InboundMailStore _local;
        private readonly LocalDomainService _domains;
        private readonly SmtpOptions _smtp;
        private readonly ILogger<BounceService> _logger;

        public BounceService(InboundMailStore local, LocalDomainService domains, IOptions<SmtpOptions> smtp, ILogger<BounceService> logger)
        {
            _local = local;
            _domains = domains;
            _smtp = smtp.Value;
            _logger = logger;
        }

        public async Task NotifySenderAsync(OutboundMessage original, string failedRecipient, string reason, CancellationToken ct)
        {
            var sender = original.mailfrom;
            if (string.IsNullOrWhiteSpace(sender)
                || sender.StartsWith("mailer-daemon@", StringComparison.OrdinalIgnoreCase)
                || !await _domains.IsLocalAsync(LocalDomainService.DomainOf(sender), ct))
            {
                return;
            }

            try
            {
                MimeMessage originalMessage;
                using (var ms = new MemoryStream(original.rawmessage, writable: false))
                {
                    originalMessage = await MimeMessage.LoadAsync(ms, ct);
                }

                var notice = new MimeMessage
                {
                    MessageId = MimeUtils.GenerateMessageId(_smtp.Domain),
                    Date = DateTimeOffset.UtcNow,
                    Subject = "Delivery Status Notification (Failure)"
                };
                notice.From.Add(new MailboxAddress("Mail Delivery Subsystem", "mailer-daemon@" + _smtp.Domain));
                notice.To.Add(MailboxAddress.Parse(sender));
                if (!string.IsNullOrEmpty(originalMessage.MessageId))
                {
                    notice.InReplyTo = originalMessage.MessageId;
                }

                var text = new StringBuilder()
                    .AppendLine($"Your message wasn't delivered to {failedRecipient}.")
                    .AppendLine()
                    .AppendLine($"Subject: {originalMessage.Subject}")
                    .AppendLine()
                    .AppendLine("The reason given was:")
                    .AppendLine(reason)
                    .ToString();

                var headers = new StringBuilder();
                foreach (var header in originalMessage.Headers)
                {
                    headers.Append(header.Field).Append(": ").Append(header.Value).Append("\r\n");
                }

                var body = new Multipart("mixed")
                {
                    new TextPart("plain") { Text = text },
                    new TextPart("rfc822-headers") { Text = headers.ToString(), ContentDisposition = new ContentDisposition(ContentDisposition.Attachment) { FileName = "original-headers.txt" } }
                };
                notice.Body = body;

                byte[] raw;
                using (var ms = new MemoryStream())
                {
                    await notice.WriteToAsync(ms, ct);
                    raw = ms.ToArray();
                }

                await _local.DeliverToLocalAsync(new[] { sender }, raw, string.Empty, spam: false, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Could not store the delivery failure notice for the sender");
            }
        }
    }
}
