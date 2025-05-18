using Microsoft.EntityFrameworkCore;
using static GPTMailServer.Models.Helper;
using static GPTMailServer.Models.MailDbModel;
using System.Data;
using System.Text;
using GPTMailServer.Models;
using System.Text.RegularExpressions;
using GPTMailServer.Services.Send;
using MimeKit;
using System.Security.Cryptography;
using System.Net.Mail;
using System.Net;

namespace GPTMailServer.Data.Repo
{
    public class ReceiveMailInbox
    {
        private readonly MailDbContext _context;
        private readonly LargeObjectService _largeObjectService;
        private readonly AccountDB _accountDB;
        private readonly IConfiguration _config;

        public ReceiveMailInbox( LargeObjectService largeObjectService, MailDbContext context, AccountDB accountDB, IConfiguration config)
        {
            
            _largeObjectService = largeObjectService;
            _context = context;
            _accountDB = accountDB;
            _config = config;
        }

        public async Task<DataResult> StoreEmail(EmailStorageRequest request)
        {
            var result = new DataResult();

            try
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted);

                try
                {
                    // Parse email data
                    var email = ParseEmailData(request.EmailData);

                    // Save main email record
                    var inbox = await CreateAndSaveInboxRecord(_context, request, email);

                    
                    if (request.Attachments != null && request.Attachments.Any())
                    {
                        var attachments = new List<InboxAttachment>();
                        var folder = _config["FileLocation:Inbox"];

                        if (string.IsNullOrEmpty(folder))
                        {
                            result.IsSuccess = false;
                            return result;
                        }

                        if(string.IsNullOrEmpty(email.MessageId))
                        {
                            email.MessageId = Guid.NewGuid().ToString();
                        }
                        var emailFolder = Path.Combine(folder, email.MessageId);
                        Directory.CreateDirectory(emailFolder);

                        foreach (var attachment in request.Attachments)
                        {
                            if (attachment == null )
                            {
                                Console.WriteLine($"Attachment has no data, skipping.");
                                continue;
                            }

                            var fileName = attachment.FileName;
                            if (string.IsNullOrEmpty(fileName))
                            {
                                fileName = $"attachment_{Guid.NewGuid()}.dat";
                            }

                            var filepath = Path.Combine(emailFolder, fileName);
                            if (File.Exists(filepath))
                            {
                                fileName = $"{Path.GetFileNameWithoutExtension(fileName)}_{Guid.NewGuid()}{Path.GetExtension(fileName)}";
                                filepath = Path.Combine(emailFolder, fileName);
                            }

                            try
                            {
                                // Save the file to disk
                                var fileData = Convert.FromBase64String(attachment.Base64Data);
                                await File.WriteAllBytesAsync(filepath, fileData);
                                var fileInfo = new FileInfo(filepath);

                                // Calculate SHA256 hash
                                string hashSha256;
                                using (var sha256 = SHA256.Create())
                                {
                                    var hashBytes = sha256.ComputeHash(fileData);
                                    hashSha256 = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
                                }

                                // Create the InboxAttachment
                                attachments.Add(new InboxAttachment
                                {
                                    inboxid = inbox.inboxid,
                                    filename = fileName,
                                    filepath = filepath,
                                    filesize = fileInfo.Length,
                                    contenttype = attachment.ContentType ?? "application/octet-stream",
                                    isinline = attachment.IsInline,
                                    contentid = attachment.ContentId,
                                    hashsha256 = hashSha256,
                                    createdat = DateTime.UtcNow,
                                    downloadcount = 0
                                    // inboxid will be set later after the parent email is saved
                                });
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error saving attachment {fileName}: {ex.Message}");
                                continue;
                            }
                        }

                    }

                    await transaction.CommitAsync();

                    result.IsSuccess = true;
                    result.Message = $"Email stored successfully. ID: {inbox.inboxid}";
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    result.IsSuccess = false;
                    result.Message = $"Error storing email: {ex.Message}";
                }
                
            }
            catch(Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"Error: {ex.Message}";
                return result;
            }

            return result;
        }

        private async Task<Inbox> CreateAndSaveInboxRecord(MailDbContext context, EmailStorageRequest request, ParsedEmail email)
        {
            if (request.Recipients == null || !request.Recipients.Any())
            {
                throw new ArgumentException("No recipients specified in the email request");
            }
            if (email.MessageId == null)
            {
                email.MessageId = ExtractMessageId(email.Headers);
                if (email.MessageId== null)
                {
                    throw new ArgumentException("Email message ID is missing");
                }
            }


            // Decode quoted-printable content if needed
            //string decodedBody = DecodeQuotedPrintable(email.TextBody ?? email.HtmlBody ?? string.Empty);
            //string decodedBody = CleanEmailBody(email.TextBody ?? email.HtmlBody ?? string.Empty);
            string decodedBody = CleanEmailBody( !string.IsNullOrWhiteSpace(email.TextBody) ? email.TextBody : !string.IsNullOrWhiteSpace(email.HtmlBody) ? StripHtml(email.HtmlBody) : string.Empty );

            // Clean up subject
            string cleanSubject = email.Subject?.Trim() ?? string.Empty;

            //string senderName = ExtractSenderName(email.Headers, email.FromName, request.From);
            string senderName = ExtractSenderName(email.Headers, email.FromName ?? string.Empty, request.From);


            Inbox? savedInbox = null;
            var errors = new List<string>();
            
            try
            {
            var mailData = await _accountDB.GetUserData(request.Recipients);
            if (mailData?.MailUserId == null)
            {
                errors.Add($"Recipient {request.Recipients} not found in database");
            }
            else
            {
                var inbox = new Inbox
                {
                    mailuserid = mailData.MailUserId.Value, // Explicitly cast nullable long to long
                    senderemail = request.From,
                    sendername = senderName, //!string.IsNullOrEmpty(email.FromName) ? email.FromName : request.From,
                    subject = cleanSubject,
                    body = decodedBody,
                    receivedat = DateTime.UtcNow,
                    isread = false,
                    isstarred = false,
                    isimportant = false,
                    hasattachments = email.Attachments?.Any() ?? false,
                    messageid = email.MessageId,
                    inreplyto = email.InReplyTo,
                    threadid = email.ThreadId ?? GenerateThreadId(email),
                    headers = email.Headers ?? new Dictionary<string, string>(),
                    labels = new List<string>(),
                    attachments = new List<InboxAttachment>()
                };

                await context.Inboxes.AddAsync(inbox);
                await context.SaveChangesAsync();

                savedInbox ??= inbox;
            }

            }
            catch (Exception ex)
                {
                    errors.Add($"Failed to save email for recipient {request.Recipients}: {ex.Message}");
                }
            

            if (savedInbox == null)
            {
                throw new AggregateException("Failed to save email for all recipients", errors.Select(e => new Exception(e)));
            }

            return savedInbox;
        }

        private string ExtractSenderName(Dictionary<string, string> headers, string fromName, string fromEmail)
        {
            // First try to get the display name from From header if available
            if (headers != null && headers.TryGetValue("From", out var fromHeader))
            {
                // Try to extract the display name from formats:
                // 1. "Display Name <email@example.com>"
                // 2. Display Name <email@example.com>
                // 3. email@example.com
                
                // Remove everything after < including the < character
                int angleBracketIndex = fromHeader.IndexOf('<');
                if (angleBracketIndex > 0)
                {
                    string senderName = fromHeader.Substring(0, angleBracketIndex)
                        .Trim() // Remove whitespace
                        .Trim('"', '\''); // Remove any surrounding quotes

                    if (!string.IsNullOrWhiteSpace(senderName))
                    {
                        return senderName;
                    }
                }
            }

            // Fall back to the parsed FromName if available
            if (!string.IsNullOrWhiteSpace(fromName))
            {
                return fromName.Trim();
            }

            // Finally, use the email address local part as a last resort
            if (!string.IsNullOrWhiteSpace(fromEmail))
            {
                var atIndex = fromEmail.IndexOf('@');
                return atIndex > 0 ? fromEmail.Substring(0, atIndex) : fromEmail;
            }

            return "Unknown Sender";
        }

        private string CleanEmailBody(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;

            // First remove the multipart boundaries and headers
            string cleaned = RemoveMultipartBoundaries(input);

            // Then decode any quoted-printable content
            return DecodeQuotedPrintable(cleaned);
        }

        private string RemoveMultipartBoundaries(string input)
        {
            // Remove multipart boundary lines and content-type headers
            var boundaryRegex = new Regex(@"^--[a-zA-Z0-9]{24,}.*$[\r\n]*", RegexOptions.Multiline);
            var contentTypeRegex = new Regex(@"^Content-Type:.*$[\r\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            var transferEncodingRegex = new Regex(@"^Content-Transfer-Encoding:.*$[\r\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase);

            string result = boundaryRegex.Replace(input, string.Empty);
            result = contentTypeRegex.Replace(result, string.Empty);
            result = transferEncodingRegex.Replace(result, string.Empty);

            // Remove any remaining empty lines at the start
            return result.TrimStart('\r', '\n');
        }

        private string DecodeQuotedPrintable(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;

            try
            {
                var encoding = Encoding.UTF8;
                return Regex.Replace(input, @"=[0-9A-F]{2}", m =>
                    encoding.GetString(new byte[] { Convert.ToByte(m.Value.Substring(1), 16) }));
            }
            catch
            {
                return input; // return original if decoding fails
            }
        }

        // Helper method to decode quoted-printable content
        private string GenerateThreadId(ParsedEmail email)
        {
            if (!string.IsNullOrEmpty(email.InReplyTo))
                return email.InReplyTo;

            // Removed the reference to 'email.References' as it does not exist in ParsedEmail
            return Guid.NewGuid().ToString();
        }

        private async Task SaveAttachments(MailDbContext context, IEnumerable<ParsedAttachment> attachments, long inboxId)
        {
            try
            {
                foreach (var attachment in attachments)
                {
                    var oid = await _largeObjectService.StoreFileAsync(attachment.Data);

                    var inboxAttachment = new InboxAttachment
                    {
                        inboxid = inboxId,
                        filename = attachment.FileName,
                        filesize = attachment.Data.Length,
                        contenttype = attachment.ContentType,
                        isinline = attachment.IsInline,
                        contentid = attachment.ContentId,
                        createdat = DateTime.UtcNow
                    };

                    await context.InboxAttachments.AddAsync(inboxAttachment);
                }

                await context.SaveChangesAsync();
            }
            catch(Exception ex)
            {
                Console.WriteLine(ex.Message);
                throw;
            }
            
        }

        //// Simplified email parser - in production use MimeKit or similar
        private ParsedEmail ParseEmailData(string emailData)
        {
            var email = new ParsedEmail();
            var lines = emailData.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            bool inHeaders = true;
            bool inBody = false;
            var bodyBuilder = new StringBuilder();

            foreach (var line in lines)
            {
                if (inHeaders)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        inHeaders = false;
                        inBody = true;
                        continue;
                    }

                    var headerParts = line.Split(new[] { ':' }, 2);
                    if (headerParts.Length == 2)
                    {
                        var key = headerParts[0].Trim();
                        var value = headerParts[1].Trim();
                        email.Headers[key] = value;

                        // Parse specific headers
                        switch (key)
                        {
                            case "Subject":
                                email.Subject = value;
                                break;
                            case "Message-ID":
                                email.MessageId = value.Trim('<', '>');
                                break;
                            case "In-Reply-To":
                                email.InReplyTo = value.Trim('<', '>');
                                break;
                            case "From":
                                var fromMatch = System.Text.RegularExpressions.Regex.Match(
                                    value, "\"(?<name>[^\"]*)\"\\s*<(?<email>[^>]*)>");
                                if (fromMatch.Success)
                                {
                                    email.FromName = fromMatch.Groups["name"].Value;
                                }
                                break;
                        }
                    }
                }
                else if (inBody)
                {
                    bodyBuilder.AppendLine(line);
                }
            }

            email.TextBody = bodyBuilder.ToString();
            return email;
        }

        private string ExtractMessageId(Dictionary<string, string> headers)
        {
            var messageIdKeys = new[] { "Message-Id", "message-id", "Message-ID", "Message.id", "message.id", "Message.Id", "Message.ID" };

            foreach (var key in messageIdKeys)
            {
                if (headers.TryGetValue(key, out var value))
                {
                    // Remove angle brackets if present
                    return value.TrimStart('<').TrimEnd('>');
                }
            }

            return Guid.NewGuid().ToString();  // or generate a new one if preferred
        }
        private string StripHtml(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return string.Empty;

            // Remove HTML tags
            string noHtml = Regex.Replace(html, @"<[^>]+>|&nbsp;", " ").Trim();

            // Decode HTML entities
            noHtml = WebUtility.HtmlDecode(noHtml);

            // Remove multiple spaces
            noHtml = Regex.Replace(noHtml, @"\s{2,}", " ");

            return noHtml;
        }
    }
}
