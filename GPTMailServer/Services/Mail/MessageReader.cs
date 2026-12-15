using System.Text;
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

        static MessageReader()
        {
            // Older mailers still send windows-1252, Shift_JIS, GB2312 and the like; .NET only decodes them once registered.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static ReadMessage Read(MimeMessage message, string fallbackSender, string localDomain)
        {
            var from = message.From.Mailboxes.FirstOrDefault() ?? message.Sender;

            // Body parts are the text/plain and text/html parts that are not attachments. Apple Mail and others split
            // the text around inline pictures, so every such part is kept, in order, instead of only the first one.
            var bodyParts = message.BodyParts.OfType<TextPart>().Where(p => !p.IsAttachment && (p.IsPlain || p.IsHtml)).ToList();
            var text = JoinParts(bodyParts.Where(p => p.IsPlain), "\n");
            var html = JoinParts(bodyParts.Where(p => p.IsHtml), "\n");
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
                    headers[name] = Limit(Clean(value), 2000);
                }
            }

            // Everything else is an attachment, whether or not the sender marked it as one: old mailers often send
            // files with only Content-Type name=..., and calendar invites come as a bare text/calendar part.
            var attachments = new List<ReadAttachment>();
            var index = 0;
            foreach (var entity in message.BodyParts)
            {
                if (entity is TextPart textPart && bodyParts.Contains(textPart))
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

                var isInline = !entity.IsAttachment && !string.IsNullOrEmpty(entity.ContentId);
                attachments.Add(new ReadAttachment
                {
                    FileName = FileNameSanitizer.Sanitize(Clean(fileName)),
                    ContentType = entity.ContentType.MimeType,
                    IsInline = isInline,
                    ContentId = string.IsNullOrEmpty(entity.ContentId) ? null : Clean(entity.ContentId),
                    Entity = entity
                });
            }

            return new ReadMessage
            {
                FromName = string.IsNullOrWhiteSpace(from?.Name) ? null : Limit(Clean(from!.Name), 255),
                FromAddress = Limit(Clean(from?.Address is { Length: > 0 } address ? address : fallbackSender), 255),
                Subject = Limit(Clean(message.Subject ?? string.Empty), 500),
                TextBody = Clean(text),
                HtmlBody = string.IsNullOrWhiteSpace(html) ? null : Clean(html),
                MessageId = Limit(Clean(messageId), 998),
                InReplyTo = string.IsNullOrWhiteSpace(message.InReplyTo) ? null : Limit(Clean(message.InReplyTo), 998),
                ThreadId = Limit(Clean(references ?? message.InReplyTo ?? messageId), 998),
                Headers = headers,
                Attachments = attachments
            };
        }

        private static string JoinParts(IEnumerable<TextPart> parts, string separator)
        {
            return string.Join(separator, parts.Select(p => p.Text).Where(t => !string.IsNullOrEmpty(t)));
        }

        /// <summary>PostgreSQL text cannot hold the NUL character, which some broken senders put in mail.</summary>
        private static string Clean(string? value) => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\0", string.Empty);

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
