using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Text;
using MimeKit;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Services.Mail
{
    public sealed record AttachmentDownload(Stream Content, string FileName, string ContentType);

    public sealed record ComposeOutcome(bool Success, string? Error, long? DraftId = null, long? SentBoxId = null);

    /// <summary>What the web pages need from a mailbox. Every call is limited to the signed-in user's own mail.</summary>
    public partial class MailboxService
    {
        public const int PageSize = 50;
        private const int MaxInlineImageBytes = 2 * 1024 * 1024;

        private readonly MailboxRepository _mail;
        private readonly AccountRepository _accounts;
        private readonly AttachmentStore _files;
        private readonly OutgoingMailService _outgoing;

        public MailboxService(MailboxRepository mail, AccountRepository accounts, AttachmentStore files, OutgoingMailService outgoing)
        {
            _mail = mail;
            _accounts = accounts;
            _files = files;
            _outgoing = outgoing;
        }

        public async Task<MailListViewModel> GetListAsync(long userId, MailboxFolder folder, string? search, int page, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            var (items, total) = folder switch
            {
                MailboxFolder.Sent => await _mail.ListSentAsync(userId, false, search, page, PageSize, ct),
                MailboxFolder.Drafts => await _mail.ListDraftsAsync(userId, search, page, PageSize, ct),
                MailboxFolder.Starred => await _mail.ListStarredAsync(userId, search, page, PageSize, ct),
                _ => await _mail.ListInboxAsync(userId, folder, search, page, PageSize, ct)
            };

            return new MailListViewModel
            {
                Folder = folder,
                Search = search,
                Page = page,
                PageSize = PageSize,
                Total = total,
                Items = items
            };
        }

        public Task<FolderCounts> GetCountsAsync(long userId, CancellationToken ct = default) => _mail.GetCountsAsync(userId, ct);

        public async Task<MailDetailViewModel?> GetInboxDetailAsync(long userId, long id, CancellationToken ct = default)
        {
            var message = await _mail.GetInboxAsync(userId, id, ct);
            if (message == null)
            {
                return null;
            }

            if (!message.isread)
            {
                await _mail.SetInboxReadAsync(userId, new[] { id }, true, ct);
            }

            var headers = message.headers ?? new Dictionary<string, string>();
            var isSpam = message.labels?.Contains(MailboxRepository.SpamLabel, StringComparer.OrdinalIgnoreCase) == true;
            return new MailDetailViewModel
            {
                Kind = MailKind.Inbox,
                Id = message.inboxid,
                Folder = message.istrash ? MailboxFolder.Trash : isSpam ? MailboxFolder.Spam : MailboxFolder.Inbox,
                Subject = message.subject ?? string.Empty,
                From = new MailAddressView { Email = message.senderemail, Name = message.sendername },
                To = ParseHeaderList(headers, "To"),
                Cc = ParseHeaderList(headers, "Cc"),
                Date = message.receivedat,
                IsStarred = message.isstarred,
                IsTrash = message.istrash,
                IsSpam = isSpam,
                HasHtml = !string.IsNullOrWhiteSpace(message.htmlbody),
                TextBody = message.body,
                MessageId = message.messageid,
                SpfResult = headers.TryGetValue("Received-SPF", out var spf) ? spf.Split(' ', 2)[0] : null,
                Attachments = message.attachments
                    .Where(a => !a.isinline)
                    .Select(a => new AttachmentView
                    {
                        Id = a.inboxattachmentsid,
                        FileName = a.filename,
                        Size = a.filesize,
                        ContentType = a.contenttype,
                        DownloadUrl = $"/Home/Attachment?kind={MailKind.Inbox}&id={a.inboxattachmentsid}"
                    }).ToList()
            };
        }

        public async Task<MailDetailViewModel?> GetSentDetailAsync(long userId, long id, MailAddressView from, CancellationToken ct = default)
        {
            var sent = await _mail.GetSentAsync(userId, id, ct);
            if (sent == null)
            {
                return null;
            }

            List<MailAddressView> Of(string type) => sent.Recipients
                .Where(r => r.type == type)
                .Select(r => new MailAddressView { Email = r.email, Name = r.name })
                .ToList();

            return new MailDetailViewModel
            {
                Kind = MailKind.Sent,
                Id = sent.sentboxid,
                Folder = MailboxFolder.Sent,
                Subject = sent.subject ?? string.Empty,
                From = from,
                To = Of("to"),
                Cc = Of("cc"),
                Bcc = Of("bcc"),
                Date = sent.sentat,
                IsStarred = sent.isstarred,
                HasHtml = !string.IsNullOrWhiteSpace(sent.htmlbody),
                TextBody = sent.body,
                MessageId = sent.messageid,
                DeliveryStatus = sent.deliverystatus,
                FailedRecipients = sent.Recipients
                    .Where(r => r.deliverystatus == "failed")
                    .Select(r => new MailAddressView { Email = r.email, Name = r.name })
                    .ToList(),
                Attachments = sent.Attachments.Select(a => new AttachmentView
                {
                    Id = a.sentboxattachmentsid,
                    FileName = a.filename,
                    Size = a.filesize,
                    ContentType = a.contenttype,
                    DownloadUrl = $"/Home/Attachment?kind={MailKind.Sent}&id={a.sentboxattachmentsid}"
                }).ToList()
            };
        }

        /// <summary>
        /// The message body as a complete HTML page for the sandboxed reading frame. Received HTML is cleaned,
        /// and inline images (cid:) are embedded so they show without the frame needing the user's cookies.
        /// </summary>
        public async Task<string?> GetBodyDocumentAsync(long userId, string kind, long id, CancellationToken ct = default)
        {
            string? html;
            string? text;
            var inline = new List<(string? ContentId, string? Path, string? ContentType, long Size)>();
            MailFolder folder;

            if (kind == MailKind.Sent)
            {
                var sent = await _mail.GetSentAsync(userId, id, ct);
                if (sent == null) return null;
                html = sent.htmlbody;
                text = sent.body;
                folder = MailFolder.Sent;
            }
            else
            {
                var message = await _mail.GetInboxAsync(userId, id, ct);
                if (message == null) return null;
                html = message.htmlbody;
                text = message.body;
                folder = MailFolder.Inbox;
                inline.AddRange(message.attachments.Where(a => !string.IsNullOrEmpty(a.contentid))
                    .Select(a => (a.contentid, a.filepath, a.contenttype, a.filesize)));
            }

            string content;
            if (!string.IsNullOrWhiteSpace(html))
            {
                content = HtmlText.SanitizeReceivedHtml(html);
                foreach (var image in inline)
                {
                    var cid = image.ContentId!.Trim('<', '>');
                    if (!content.Contains("cid:" + cid, StringComparison.OrdinalIgnoreCase) || image.Size > MaxInlineImageBytes
                        || image.ContentType == null || !image.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    await using var stream = _files.OpenRead(folder, image.Path);
                    if (stream == null) continue;
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms, ct);
                    var dataUri = $"data:{image.ContentType};base64,{Convert.ToBase64String(ms.ToArray())}";
                    content = Regex.Replace(content, "cid:" + Regex.Escape(cid), dataUri, RegexOptions.IgnoreCase);
                }
            }
            else
            {
                content = "<div style=\"white-space:pre-wrap;font-family:inherit\">" + Linkify(WebUtility.HtmlEncode(text ?? string.Empty)) + "</div>";
            }

            return "<!DOCTYPE html><html><head><meta charset=\"utf-8\">"
                + "<style>body{margin:0;font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#222;word-wrap:break-word;}img{max-width:100%;height:auto;}blockquote{margin:0 0 0 .8ex;border-left:1px solid #ccc;padding-left:1ex;}</style>"
                + "</head><body>" + content + "</body></html>";
        }

        public async Task<AttachmentDownload?> OpenAttachmentAsync(long userId, string kind, long attachmentId, CancellationToken ct = default)
        {
            switch (kind)
            {
                case MailKind.Inbox:
                {
                    var a = await _mail.GetInboxAttachmentAsync(userId, attachmentId, ct);
                    var stream = a == null ? null : _files.OpenRead(MailFolder.Inbox, a.filepath);
                    if (a == null || stream == null) return null;
                    await _mail.IncrementInboxDownloadAsync(attachmentId, ct);
                    return new AttachmentDownload(stream, a.filename, a.contenttype ?? "application/octet-stream");
                }
                case MailKind.Sent:
                {
                    var a = await _mail.GetSentAttachmentAsync(userId, attachmentId, ct);
                    var stream = a == null ? null : _files.OpenRead(MailFolder.Sent, a.filepath);
                    if (a == null || stream == null) return null;
                    await _mail.IncrementSentDownloadAsync(attachmentId, ct);
                    return new AttachmentDownload(stream, a.filename, a.contenttype ?? "application/octet-stream");
                }
                case MailKind.Draft:
                {
                    var a = await _mail.GetDraftAttachmentAsync(userId, attachmentId, ct);
                    var stream = a == null ? null : _files.OpenRead(MailFolder.Draft, a.FilePath);
                    if (a == null || stream == null) return null;
                    return new AttachmentDownload(stream, a.FileName ?? "attachment", a.ContentType);
                }
                default:
                    return null;
            }
        }

        // ---------- compose, drafts and sending ----------

        public async Task<DraftViewModel?> GetDraftAsync(long userId, long draftId, CancellationToken ct = default)
        {
            var draft = await _mail.GetDraftAsync(userId, draftId, ct);
            if (draft == null)
            {
                return null;
            }

            string Join(string type) => string.Join(", ", draft.Recipients.Where(r => r.Type == type)
                .Select(r => string.IsNullOrWhiteSpace(r.Name) ? r.Email : new MailboxAddress(r.Name, r.Email).ToString()));

            return new DraftViewModel
            {
                Id = draft.DraftsBoxId,
                To = Join("to"),
                Cc = Join("cc"),
                Bcc = Join("bcc"),
                Subject = draft.Subject ?? string.Empty,
                Body = draft.Body ?? string.Empty,
                Attachments = draft.Attachments.Select(a => new AttachmentView
                {
                    Id = a.DraftBoxAttachmentsId,
                    FileName = a.FileName ?? "attachment",
                    Size = a.FileSize,
                    ContentType = a.ContentType,
                    DownloadUrl = $"/Home/Attachment?kind={MailKind.Draft}&id={a.DraftBoxAttachmentsId}"
                }).ToList()
            };
        }

        /// <summary>Saves the compose window as a draft (creating it or updating it). Addresses may be incomplete in a draft.</summary>
        public async Task<ComposeOutcome> SaveDraftAsync(long userId, ComposeForm form, IReadOnlyCollection<long>? removeAttachmentIds = null, CancellationToken ct = default)
        {
            DraftsBox? draft = null;
            if (form.DraftId is > 0)
            {
                draft = await _mail.GetDraftAsync(userId, form.DraftId.Value, ct);
                if (draft == null)
                {
                    return new ComposeOutcome(false, "That draft no longer exists.");
                }
            }

            draft ??= new DraftsBox { MailUserId = userId, CreatedAt = DateTime.UtcNow, Status = "draft" };
            draft.Subject = Limit(form.Subject, OutgoingMailService.MaxSubjectLength);
            draft.Body = HtmlText.SanitizeComposeHtml(form.Body);
            draft.InReplyTo = form.InReplyTo;
            draft.CreatedAt = DateTime.UtcNow;

            _mail.RemoveDraftRecipients(draft);
            AddDraftRecipients(draft, form.To, "to");
            AddDraftRecipients(draft, form.Cc, "cc");
            AddDraftRecipients(draft, form.Bcc, "bcc");

            if (removeAttachmentIds != null)
            {
                foreach (var attachment in draft.Attachments.Where(a => removeAttachmentIds.Contains(a.DraftBoxAttachmentsId)).ToList())
                {
                    draft.Attachments.Remove(attachment);
                    _mail.RemoveDraftAttachment(attachment);
                }
            }

            if (form.Attachments.Count > 0)
            {
                var directory = _files.CreateMessageDirectory(MailFolder.Draft, userId);
                foreach (var upload in form.Attachments.Where(f => f.Length > 0))
                {
                    await using var stream = upload.OpenReadStream();
                    var stored = await _files.SaveAsync(directory, upload.FileName, stream, ct);
                    draft.Attachments.Add(new DraftBoxAttachment
                    {
                        FileName = stored.FileName,
                        FilePath = stored.FullPath,
                        FileSize = stored.Size,
                        ContentType = ContentTypeOrDefault(upload.ContentType),
                        HashSha256 = stored.Sha256,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            draft.HasAttachments = draft.Attachments.Count > 0;
            await _mail.SaveDraftAsync(draft, ct);
            return new ComposeOutcome(true, null, draft.DraftsBoxId);
        }

        public Task<bool> DeleteDraftAsync(long userId, long draftId, CancellationToken ct = default)
        {
            return _mail.DeleteDraftAsync(userId, draftId, ct);
        }

        /// <summary>Sends from the web compose window. The sender is always the signed-in user.</summary>
        public async Task<ComposeOutcome> SendAsync(long userId, ComposeForm form, CancellationToken ct = default)
        {
            var user = await _accounts.FindByIdAsync(userId, ct);
            if (user == null)
            {
                return new ComposeOutcome(false, "Your account could not be found. Sign in again.");
            }

            if (!TryParseAddresses(form.To, out var to, out var badTo)
                || !TryParseAddresses(form.Cc, out var cc, out badTo)
                || !TryParseAddresses(form.Bcc, out var bcc, out badTo))
            {
                return new ComposeOutcome(false, $"\"{badTo}\" is not a valid email address.");
            }

            var attachments = new List<OutgoingAttachment>();
            DraftsBox? draft = null;
            if (form.DraftId is > 0)
            {
                draft = await _mail.GetDraftAsync(userId, form.DraftId.Value, ct);
                if (draft != null)
                {
                    foreach (var a in draft.Attachments)
                    {
                        var path = a.FilePath;
                        attachments.Add(new OutgoingAttachment
                        {
                            FileName = a.FileName ?? "attachment",
                            ContentType = a.ContentType,
                            OpenAsync = _ => Task.FromResult(_files.OpenRead(MailFolder.Draft, path) ?? throw new FileNotFoundException("A draft attachment is missing.", a.FileName))
                        });
                    }
                }
            }

            foreach (var upload in form.Attachments.Where(f => f.Length > 0))
            {
                var file = upload;
                attachments.Add(new OutgoingAttachment
                {
                    FileName = file.FileName,
                    ContentType = ContentTypeOrDefault(file.ContentType),
                    OpenAsync = _ => Task.FromResult(file.OpenReadStream())
                });
            }

            var html = HtmlText.SanitizeComposeHtml(form.Body);
            var result = await _outgoing.SendAsync(new OutgoingMail
            {
                SenderUserId = user.mailuserid,
                From = new MailboxAddress(user.fullname, user.emailaddress),
                To = to,
                Cc = cc,
                Bcc = bcc,
                Subject = form.Subject?.Trim(),
                HtmlBody = string.IsNullOrWhiteSpace(HtmlText.ToPlainText(html)) && !html.Contains("<img", StringComparison.OrdinalIgnoreCase) ? null : html,
                InReplyTo = string.IsNullOrWhiteSpace(form.InReplyTo) ? draft?.InReplyTo : form.InReplyTo,
                Attachments = attachments
            }, ct);

            if (!result.Success)
            {
                return new ComposeOutcome(false, result.Error);
            }

            if (draft != null)
            {
                await _mail.DeleteDraftAsync(userId, draft.DraftsBoxId, ct);
            }

            return new ComposeOutcome(true, null, SentBoxId: result.SentBoxId);
        }

        /// <summary>Creates a draft for Reply, Reply all or Forward, quoting the original like Gmail does.</summary>
        public async Task<ComposeOutcome> CreateResponseDraftAsync(long userId, string kind, long id, string mode, CancellationToken ct = default)
        {
            var user = await _accounts.FindByIdAsync(userId, ct);
            if (user == null)
            {
                return new ComposeOutcome(false, "Your account could not be found. Sign in again.");
            }

            string subject, fromLine, quotedHtml, messageId;
            DateTime date;
            List<MailAddressView> to, cc;
            MailAddressView sender;
            var copyFiles = new List<(string Name, string? Path, string? ContentType, MailFolder Folder)>();

            if (kind == MailKind.Sent)
            {
                var sent = await _mail.GetSentAsync(userId, id, ct);
                if (sent == null) return new ComposeOutcome(false, "That message no longer exists.");
                subject = sent.subject ?? string.Empty;
                messageId = sent.messageid;
                date = sent.sentat;
                sender = new MailAddressView { Email = user.emailaddress, Name = user.fullname };
                to = sent.Recipients.Where(r => r.type == "to").Select(r => new MailAddressView { Email = r.email, Name = r.name }).ToList();
                cc = sent.Recipients.Where(r => r.type == "cc").Select(r => new MailAddressView { Email = r.email, Name = r.name }).ToList();
                quotedHtml = string.IsNullOrWhiteSpace(sent.htmlbody) ? HtmlText.TextToHtml(sent.body) : HtmlText.SanitizeReceivedHtml(sent.htmlbody);
                copyFiles.AddRange(sent.Attachments.Select(a => (a.filename, a.filepath, a.contenttype, MailFolder.Sent)));
            }
            else
            {
                var inbox = await _mail.GetInboxAsync(userId, id, ct);
                if (inbox == null) return new ComposeOutcome(false, "That message no longer exists.");
                var headers = inbox.headers ?? new Dictionary<string, string>();
                subject = inbox.subject ?? string.Empty;
                messageId = inbox.messageid;
                date = inbox.receivedat;
                sender = new MailAddressView { Email = inbox.senderemail, Name = inbox.sendername };
                if (headers.TryGetValue("Reply-To", out var replyTo) && InternetAddressList.TryParse(replyTo, out var replyList)
                    && replyList.Mailboxes.FirstOrDefault() is { } replyMailbox)
                {
                    sender = new MailAddressView { Email = replyMailbox.Address, Name = replyMailbox.Name };
                }

                to = ParseHeaderList(headers, "To").ToList();
                cc = ParseHeaderList(headers, "Cc").ToList();
                quotedHtml = string.IsNullOrWhiteSpace(inbox.htmlbody) ? HtmlText.TextToHtml(inbox.body) : HtmlText.SanitizeReceivedHtml(inbox.htmlbody);
                copyFiles.AddRange(inbox.attachments.Where(a => !a.isinline).Select(a => (a.filename, a.filepath, a.contenttype, MailFolder.Inbox)));
            }

            fromLine = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(sender.Name) ? sender.Email : $"{sender.Name} <{sender.Email}>");
            var dateText = date.ToString("ddd, d MMM yyyy 'at' HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

            var form = new ComposeForm();
            string body;
            if (mode == "forward")
            {
                form.Subject = subject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase) ? subject : "Fwd: " + subject;
                var header = new StringBuilder()
                    .Append("---------- Forwarded message ---------<br>")
                    .Append("From: ").Append(fromLine).Append("<br>")
                    .Append("Date: ").Append(WebUtility.HtmlEncode(dateText)).Append("<br>")
                    .Append("Subject: ").Append(WebUtility.HtmlEncode(subject)).Append("<br>")
                    .Append("To: ").Append(WebUtility.HtmlEncode(string.Join(", ", to.Select(t => t.Email)))).Append("<br><br>");
                body = "<div><br></div><div>" + header + quotedHtml + "</div>";
            }
            else
            {
                form.Subject = subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? subject : "Re: " + subject;
                form.InReplyTo = messageId;
                var recipients = new List<MailAddressView> { sender };
                var ccList = new List<MailAddressView>();
                if (mode == "replyall")
                {
                    recipients.AddRange(to);
                    ccList.AddRange(cc);
                }

                bool IsMe(MailAddressView a) => string.Equals(a.Email, user.emailaddress, StringComparison.OrdinalIgnoreCase);
                var toList = recipients.Where(a => !IsMe(a)).DistinctBy(a => a.Email.ToLowerInvariant()).ToList();
                if (toList.Count == 0) toList = recipients.Take(1).ToList();
                form.To = string.Join(", ", toList.Select(a => a.Email));
                form.Cc = string.Join(", ", ccList.Where(a => !IsMe(a) && !toList.Any(t => t.Email.Equals(a.Email, StringComparison.OrdinalIgnoreCase))).Select(a => a.Email));
                body = $"<div><br></div><div>On {WebUtility.HtmlEncode(dateText)}, {fromLine} wrote:<br></div><blockquote>{quotedHtml}</blockquote>";
            }

            form.Body = body;
            var saved = await SaveDraftAsync(userId, form, null, ct);
            if (!saved.Success || mode != "forward" || copyFiles.Count == 0)
            {
                return saved;
            }

            // Forwarding keeps the attachments, so copy them into the new draft.
            var draft = await _mail.GetDraftAsync(userId, saved.DraftId!.Value, ct);
            if (draft == null) return saved;
            var directory = _files.CreateMessageDirectory(MailFolder.Draft, userId);
            foreach (var file in copyFiles)
            {
                await using var source = _files.OpenRead(file.Folder, file.Path);
                if (source == null) continue;
                var stored = await _files.SaveAsync(directory, file.Name, source, ct);
                draft.Attachments.Add(new DraftBoxAttachment
                {
                    FileName = stored.FileName,
                    FilePath = stored.FullPath,
                    FileSize = stored.Size,
                    ContentType = ContentTypeOrDefault(file.ContentType),
                    HashSha256 = stored.Sha256,
                    CreatedAt = DateTime.UtcNow
                });
            }

            draft.HasAttachments = draft.Attachments.Count > 0;
            await _mail.SaveDraftAsync(draft, ct);
            return saved;
        }

        // ---------- helpers ----------

        public static bool TryParseAddresses(string? text, out List<MailboxAddress> addresses, out string? invalid)
        {
            addresses = new List<MailboxAddress>();
            invalid = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            foreach (var piece in SplitAddresses(text))
            {
                if (!MailboxAddress.TryParse(ParserOptions.Default, piece, out var mailbox)
                    || !Smtp.SmtpSession.IsValidMailbox(mailbox.Address)
                    || !mailbox.Address.Contains('.', StringComparison.Ordinal))
                {
                    invalid = piece.Trim();
                    return false;
                }

                if (!addresses.Any(a => a.Address.Equals(mailbox.Address, StringComparison.OrdinalIgnoreCase)))
                {
                    addresses.Add(mailbox);
                }
            }

            return true;
        }

        /// <summary>Splits "a@x.com, Name <b@y.com>; c@z.com" on commas and semicolons that are not inside quotes or angle brackets.</summary>
        private static IEnumerable<string> SplitAddresses(string text)
        {
            var current = new StringBuilder();
            var inQuotes = false;
            var inAngle = false;
            foreach (var c in text)
            {
                if (c == '"') inQuotes = !inQuotes;
                else if (c == '<' && !inQuotes) inAngle = true;
                else if (c == '>' && !inQuotes) inAngle = false;

                if ((c == ',' || c == ';' || c == '\n') && !inQuotes && !inAngle)
                {
                    if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
                    current.Clear();
                    continue;
                }

                current.Append(c);
            }

            if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
        }

        private static void AddDraftRecipients(DraftsBox draft, string? text, string type)
        {
            foreach (var piece in string.IsNullOrWhiteSpace(text) ? Enumerable.Empty<string>() : SplitAddresses(text))
            {
                var email = piece;
                string? name = null;
                if (MailboxAddress.TryParse(ParserOptions.Default, piece, out var mailbox))
                {
                    email = mailbox.Address;
                    name = string.IsNullOrWhiteSpace(mailbox.Name) ? null : mailbox.Name;
                }

                draft.Recipients.Add(new DraftsBoxRecipient
                {
                    Email = Limit(email, 255)!,
                    Name = Limit(name, 255),
                    Type = type,
                    DeliveryStatus = "draft"
                });
            }
        }

        private static IReadOnlyList<MailAddressView> ParseHeaderList(Dictionary<string, string> headers, string name)
        {
            if (!headers.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value)
                || !InternetAddressList.TryParse(value, out var list))
            {
                return Array.Empty<MailAddressView>();
            }

            return list.Mailboxes.Select(m => new MailAddressView { Email = m.Address, Name = string.IsNullOrWhiteSpace(m.Name) ? null : m.Name }).ToList();
        }

        private static string ContentTypeOrDefault(string? contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType) || !ContentType.TryParse(contentType, out var parsed))
            {
                return "application/octet-stream";
            }

            var mime = parsed.MimeType;
            return mime.Length > 100 ? "application/octet-stream" : mime;
        }

        private static string? Limit(string? value, int max) => value == null || value.Length <= max ? value : value[..max];

        private static string Linkify(string encodedText)
        {
            return UrlPattern().Replace(encodedText, m => $"<a href=\"{m.Value}\" rel=\"noopener noreferrer\">{m.Value}</a>");
        }

        [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)]
        private static partial Regex UrlPattern();
    }
}
