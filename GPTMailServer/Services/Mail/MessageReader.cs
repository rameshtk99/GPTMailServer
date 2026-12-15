using GPTMailServer.Text;
using MimeKit;

namespace GPTMailServer.Services.Mail
{
    public sealed class ReadAttachment
    {
        public required string FileName { get; init; }
        public required string ContentType { get; init; }
        public bool IsInline { get; init; }
        public string? ContentId { get; init; }
        public required MimeEntity Entity { get; init; }

        public async Task WriteContentAsync(Stream destination, CancellationToken ct)
        {
            switch (Entity)
            {
                case MimePart part when part.Content != null:
                    await part.Content.DecodeToAsync(destination, ct);
                    break;
                case MessagePart messagePart when messagePart.Message != null:
                    await messagePart.Message.WriteToAsync(destination, ct);
                    break;
            }
        }
    }

    public sealed class ReadMessage
    {
        public string? FromName { get; init; }
        public string FromAddress { get; init; } = string.Empty;
        public string Subject { get; init; } = string.Empty;
        public string TextBody { get; init; } = string.Empty;
        public string? HtmlBody { get; init; }
        public required string MessageId { get; init; }
        public string? InReplyTo { get; init; }
        public string? ThreadId { get; init; }
        public Dictionary<string, string> Headers { get; init; } = new();
        public List<ReadAttachment> Attachments { get; init; } = new();
    }

    /// <summary>Pulls what the mailbox stores (sender, subject, text, HTML, attachments) out of a MIME message.</summary>
    public static class MessageReader
    {
        private static readonly string[] KeptHeaders =
        {
            "From", "To", "Cc", "Reply-To", "Date", "Subject", "Message-ID", "In-Reply-To", "References",
            "Return-Path", "Received-SPF", "Authentication-Results", "DKIM-Signature", "List-Unsubscribe"
        };

        public static ReadMessage Read(MimeMessage message, string fallbackSender, string localDomain)
        {
            var from = message.From.Mailboxes.FirstOrDefault() ?? message.Sender;
            var html = message.HtmlBody;
            var text = message.TextBody;
            if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(html))
            {
                text = HtmlText.ToPlainText(html);
            }

            var messageId = string.IsNullOrWhiteSpace(message.MessageId)
                ? MimeKit.Utils.MimeUtils.GenerateMessageId(string.IsNullOrWhiteSpace(localDomain) ? "localhost" : localDomain)
                : message.MessageId;

            var references = message.References.Count > 0 ? message.References[0] : null;

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in KeptHeaders)
            {
                var value = message.Headers[name];
                if (!string.IsNullOrEmpty(value))
                {
                    headers[name] = value.Length > 2000 ? value[..2000] : value;
                }
            }

            var attachments = new List<ReadAttachment>();
            var textPart = message.BodyParts.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsPlain);
            var htmlPart = message.BodyParts.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsHtml);
            var index = 0;
            foreach (var entity in message.BodyParts)
            {
                if (ReferenceEquals(entity, textPart) || ReferenceEquals(entity, htmlPart))
                {
                    continue;
                }

                var isInline = !entity.IsAttachment && !string.IsNullOrEmpty(entity.ContentId);
                if (!entity.IsAttachment && !isInline)
                {
                    continue;
                }

                index++;
                string fileName;
                if (entity is MimePart part)
                {
                    fileName = part.FileName ?? $"attachment-{index}{GuessExtension(part.ContentType.MimeType)}";
                }
                else if (entity is MessagePart messagePart)
                {
                    fileName = (messagePart.Message?.Subject is { Length: > 0 } s ? s : $"message-{index}") + ".eml";
                }
                else
                {
                    continue;
                }

                attachments.Add(new ReadAttachment
                {
                    FileName = FileNameSanitizer.Sanitize(fileName),
                    ContentType = entity.ContentType.MimeType,
                    IsInline = isInline,
                    ContentId = entity.ContentId,
                    Entity = entity
                });
            }

            return new ReadMessage
            {
                FromName = string.IsNullOrWhiteSpace(from?.Name) ? null : Limit(from!.Name, 255),
                FromAddress = Limit(from?.Address ?? fallbackSender, 255),
                Subject = Limit(message.Subject ?? string.Empty, 500),
                TextBody = text ?? string.Empty,
                HtmlBody = string.IsNullOrWhiteSpace(html) ? null : html,
                MessageId = Limit(messageId, 998),
                InReplyTo = string.IsNullOrWhiteSpace(message.InReplyTo) ? null : Limit(message.InReplyTo, 998),
                ThreadId = Limit(references ?? message.InReplyTo ?? messageId, 998),
                Headers = headers,
                Attachments = attachments
            };
        }

        private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];

        private static string GuessExtension(string mimeType)
        {
            return mimeType.ToLowerInvariant() switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "application/pdf" => ".pdf",
                "text/plain" => ".txt",
                "text/calendar" => ".ics",
                _ => ".bin"
            };
        }
    }
}
