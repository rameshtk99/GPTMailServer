using GPTMailServer.Models;
using static GPTMailServer.Models.Helper;
using MimeKit;
using DnsClient;
using MailKit.Net.Smtp;
using MailKit.Security;
using System.Text;
using System.Data;
using GPTMailServer.Data.Repo;


namespace GPTMailServer.Services.Send
{
    public class SendMail
    {
       
        private readonly ILogger<SendMail> _logger;
        private readonly KeySignManager _keySignManager;
        private readonly AccountDB _accountDB;
        private readonly IConfiguration _configuration;
        private readonly ReceiveMailInbox _receivebox;

        public SendMail( ILogger<SendMail> logger, KeySignManager keySignManager, AccountDB accountDB, IConfiguration configuration, ReceiveMailInbox receuvebox)
        {
            _logger = logger;
            _keySignManager = keySignManager;
            _accountDB = accountDB;
            _configuration = configuration;
            _receivebox = receuvebox;
        }

        

        public async Task<DataResult<EmailRequest>> SendEmailAsync(EmailRequest emailRequest)
        {
            DataResult<EmailRequest> result = new DataResult<EmailRequest>();

            try
            {
                // Create the MimeMessage
                var mailMessage = new MimeMessage();
                mailMessage.From.Add(new MailboxAddress(emailRequest.SenderName, emailRequest.Sender));
                //mailMessage.To.Add(new MailboxAddress("", emailRequest.Recipient));

                // Add recipients
                foreach (var recipient in emailRequest.Recipient)
                {
                    mailMessage.To.Add(new MailboxAddress("", recipient));
                }
                // Add CC recipients (if any)
                if (emailRequest.ccRecipient != null && emailRequest.ccRecipient.Any())
                {
                    foreach (var ccRecipient in emailRequest.ccRecipient)
                    {
                        mailMessage.Cc.Add(new MailboxAddress("", ccRecipient));
                    }
                }
                // Add BCC recipients (if any)
                if (emailRequest.bccRecipient != null && emailRequest.bccRecipient.Any())
                {
                    foreach (var bccRecipient in emailRequest.bccRecipient)
                    {
                        mailMessage.Bcc.Add(new MailboxAddress("", bccRecipient));
                    }
                }


                // Set subject and body
                mailMessage.Subject = emailRequest.Subject;
                mailMessage.Body = new TextPart("plain")
                {
                    Text = emailRequest.Body
                };

                var relayResult = await RelayEmailAsync(mailMessage);

                if (relayResult.IsSuccess)
                {
                    result.IsSuccess = true;
                    result.Message = "Email relayed successfully.";
                }
                else
                {
                    result.IsSuccess = false;
                    result.Message = relayResult.Message;
                }
                return result;
            }
            catch (Exception ex)
            {
                // Handle exceptions and set the result
                result.IsSuccess = false;
                result.Message = $"Failed to send email: {ex.Message}";
            }

            return result;
        }
        public async Task<DataResult<SingleMailRequest>> SendSingleEmailAsync(SingleMailRequest emailRequest)
        {
            DataResult<SingleMailRequest> result = new DataResult<SingleMailRequest>();

            try
            {
                // Create the MimeMessage
                var mailMessage = new MimeMessage();
                mailMessage.From.Add(new MailboxAddress(emailRequest.SenderName, emailRequest.Sender));
                mailMessage.To.Add(new MailboxAddress("", emailRequest.Recipient));
                if (emailRequest.ccRecipient != null && emailRequest.ccRecipient.Any())
                {
                    foreach (var bccRecipient in emailRequest.ccRecipient)
                    {
                        mailMessage.Cc.Add(new MailboxAddress("", emailRequest.ccRecipient));
                    }
                }
                // Add BCC recipients (if any)
                if (emailRequest.bccRecipient != null && emailRequest.bccRecipient.Any())
                {
                    foreach (var bccRecipient in emailRequest.bccRecipient)
                    {
                        mailMessage.Bcc.Add(new MailboxAddress("", emailRequest.bccRecipient));
                    }
                }

                // Set subject and body
                mailMessage.Subject = emailRequest.Subject;
                mailMessage.Body = new TextPart("plain")
                {
                    Text = emailRequest.Body
                };

                var relayResult = await RelayEmailAsync(mailMessage);

                if (relayResult.IsSuccess)
                {
                    result.IsSuccess = true;
                    result.Message = "Email relayed successfully.";
                }
                else
                {
                    result.IsSuccess = false;
                    result.Message = relayResult.Message;
                }
                return result;
            }
            catch (Exception ex)
            {
                // Handle exceptions and set the result
                result.IsSuccess = false;
                result.Message = $"Failed to send email: {ex.Message}";
            }

            return result;
        }
        private async Task<DataResult> RelayEmailAsync(MimeMessage message)
        {
            DataResult result = new DataResult();
            try
            {
                var allRecipients = message.To.Mailboxes.Select(m => new { Type = "To", Mailbox = m })
                    .Concat(message.Cc.Mailboxes.Select(m => new { Type = "Cc", Mailbox = m }))
                    .Concat(message.Bcc.Mailboxes.Select(m => new { Type = "Bcc", Mailbox = m }))
                    .GroupBy(m => m.Mailbox.Domain)
                    .ToList();

                bool allEmailsSent = true;
                StringBuilder errorMessages = new StringBuilder();

                var tasks = allRecipients.Select(async domainGroup =>
                {
                    var domain = domainGroup.Key;
                    var recipientsInDomain = domainGroup.ToList();

                    try
                    {
                        var mxRecord = await GetMxRecordAsync(domain);
                        if (mxRecord != null)
                        {
                            using (var smtpClient = new SmtpClient())
                            {
                                if (await ConnectWithRetryAsync(smtpClient, mxRecord))
                                {
                                    var domainMessage = new MimeMessage();
                                    domainMessage.From.Add(message.From.Mailboxes.First());
                                    domainMessage.Subject = message.Subject;
                                    domainMessage.Body = message.Body;

                                    foreach (var recipient in recipientsInDomain)
                                    {
                                        switch (recipient.Type)
                                        {
                                            case "To":
                                                domainMessage.To.Add(new MailboxAddress(recipient.Mailbox.Name, recipient.Mailbox.Address));
                                                break;
                                            case "Cc":
                                                domainMessage.Cc.Add(new MailboxAddress(recipient.Mailbox.Name, recipient.Mailbox.Address));
                                                break;
                                            case "Bcc":
                                                domainMessage.Bcc.Add(new MailboxAddress(recipient.Mailbox.Name, recipient.Mailbox.Address));
                                                break;
                                        }
                                    }

                                    var senderAddress = domainMessage.From.Mailboxes.FirstOrDefault()?.Address;
                                    if (!string.IsNullOrEmpty(senderAddress))
                                    {
                                        var domainid = new System.Net.Mail.MailAddress(senderAddress).Host;
                                        domainMessage.MessageId = $"<{Guid.NewGuid().ToString()}@{domainid}>";
                                    }


                                    await smtpClient.SendAsync(domainMessage);
                                    await smtpClient.DisconnectAsync(true);
                                }
                                else
                                {
                                    errorMessages.AppendLine($"Failed to connect to {mxRecord} for domain {domain}.");
                                    allEmailsSent = false;
                                }
                            }
                        }
                        else
                        {
                            errorMessages.AppendLine($"No MX records found for domain: {domain}");
                            allEmailsSent = false;
                        }
                    }
                    catch (Exception ex)
                    {
                        errorMessages.AppendLine($"Error relaying email to domain {domain}: {ex.Message}");
                        allEmailsSent = false;
                    }
                }).ToList();

                await Task.WhenAll(tasks);

                if (allEmailsSent)
                {
                    result.IsSuccess = true;
                    result.Message = "All emails sent successfully!";
                }
                else
                {
                    result.IsSuccess = false;
                    result.Message = $"Some emails failed to send. Errors: {errorMessages}";
                }

                return result;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"Unexpected error relaying email: {ex.Message}";
                return result;
            }
        }


        public async Task<DataResult<DynamicMailRequest>> SendDynamicEmailAsyc(DynamicMailRequest emailRequest)
        {
            //build raw message
            var rawMessage = BuildRawEmail(emailRequest);

            //update sender name 
            var senderName = Convert.ToString(emailRequest.SenderName);


            await DynamicRelayEmailAsync (senderName, emailRequest.Sender, emailRequest.Recipient, emailRequest.ccRecipient, emailRequest.bccRecipient, rawMessage);


            return new DataResult<DynamicMailRequest>
            {
                IsSuccess = true,
                Message = "Bulk email sent successfully",
                //Data = emailRequest
            };
        }
        private async Task DynamicRelayEmailAsync(string? senderName, string? senderEmail, List<string>? recipients, List<string>? ccRecipients, List<string>? bccRecipients, string rawMessage)
        {
            var localdomain = _configuration["SMTP:Domain"];

            // Combine all recipients and group by domain
            var allRecipients = (recipients ?? Enumerable.Empty<string>())
                    .Select(m => new { Type = "To", Mailbox = new { Address = m, Domain = m.Contains('@') ? m.Split('@')[1] : "invalid-domain" } })
                    .Concat((ccRecipients ?? Enumerable.Empty<string>())
                    .Select(m => new { Type = "Cc", Mailbox = new { Address = m, Domain = m.Contains('@') ? m.Split('@')[1] : "invalid-domain" } }))
                    .Concat((bccRecipients ?? Enumerable.Empty<string>())
                    .Select(m => new { Type = "Bcc", Mailbox = new { Address = m, Domain = m.Contains('@') ? m.Split('@')[1] : "invalid-domain" } }))
                    .GroupBy(m => m.Mailbox.Domain)
                    .ToList();

            //bool allEmailsSent = true;
            StringBuilder errorMessages = new StringBuilder();

            // Parse a clean message once (with To/Cc, and no Bcc)
            //var message = ParseMimeMessage(senderName, senderEmail, new List<dynamic> { recipients }, new List<dynamic> { ccRecipients }, rawMessage);

            var recipientList = new List<dynamic>();
            if (recipients != null) recipientList.Add(recipients);

            var ccList = new List<dynamic>();
            if (ccRecipients != null) ccList.Add(ccRecipients);

            
            var message = ParseMimeMessage(senderName, senderEmail, recipientList, ccList, rawMessage);


            // Add DKIM signature
            var signedMessage = _keySignManager.SignMessageWithDkim(message);
            if (signedMessage.Result == null)
            {
                errorMessages.AppendLine($"Failed to sign the message.");
                return;
            }

            if(senderEmail==null)
            {
                return;
            }
            long isSaved = await _accountDB.SaveSentMailintoDB(message, senderEmail);
            //long isSaved = await _accountDB.SaveSentMailintoDB(await signedMessage, senderEmail);


            if (isSaved == 0)
            {
                errorMessages.AppendLine($"Failed to save the message into the database.");
                return;
            }
            // add code to remove bcc from header
            signedMessage.Result.Bcc.Clear();

            foreach (var domainGroup in allRecipients)
            {
                var domain = domainGroup.Key;
                var recipientsInDomain = domainGroup.ToList();

                // this code for send mail to local domain
                if (domain == localdomain)
                {
                    foreach (var recipient in recipientsInDomain)
                    {
                        var recipientAddress = recipient.Mailbox.Address;
                        if (recipientAddress != null)
                        {
                            var emaildata = new EmailStorageRequest
                            {
                                From = senderEmail,
                                Recipients = recipientAddress,
                                EmailData = signedMessage.Result.ToString()
                            };

                            await _receivebox.StoreEmail(emaildata);
                            await _accountDB.UpdateDeliveryReport(isSaved, recipientAddress);
                            Console.WriteLine($"Email sent to {recipientAddress} via local domain.");
                        }
                    }

                    continue;
                }
                // code from here to external Domain
                try
                {
                    var mxRecord = await GetMxRecordAsync(domain);
                    if (mxRecord == null)
                    {
                        errorMessages.AppendLine($"No MX records found for domain: {domain}");
                        continue;
                    }

                    using (var smtpClient = new SmtpClient())
                    {
                        if (!await ConnectWithRetryAsync(smtpClient, mxRecord))
                        {
                            errorMessages.AppendLine($"Failed to connect to {mxRecord} for domain {domain}.");
                            continue;
                        }

                        foreach (var recipient in recipientsInDomain)
                        {
                            try
                            {
                                var envelopeRecipient = new MailboxAddress("", recipient.Mailbox.Address);
                                //var emailaddress = recipient.Mailbox.Address;
                                // send email without signing
                                //await smtpClient.SendAsync(
                                //message, // MIME message with headers only showing To/Cc 
                                //new MailboxAddress(senderName, senderEmail), // Envelope sender
                                //new List<MailboxAddress> { envelopeRecipient }, // Envelope recipients (RCPT TO)
                                //CancellationToken.None
                                // With this corrected line:

                                // Send the signed message
                                await smtpClient.SendAsync(
                                    FormatOptions.Default, // Specify the format options
                                    signedMessage.Result,  // Use the result of the Task<MimeMessage>
                                    new MailboxAddress(senderName, senderEmail), // Envelope sender
                                    new List<MailboxAddress> { envelopeRecipient }, // Envelope recipients (RCPT TO)
                                    CancellationToken.None
                                );

                                await _accountDB.UpdateDeliveryReport(isSaved, recipient.Mailbox.Address);
                                Console.WriteLine($"Email sent to {envelopeRecipient} via {mxRecord}");

                            }
                            catch (Exception ex)
                            {
                                errorMessages.AppendLine($"Failed sending to domain {recipient}");
                                Console.WriteLine($"Failed sending to domain {recipient}: {ex.Message}");
                                continue;
                            }
                        }
                        await smtpClient.DisconnectAsync(true);
                    }
                }
                catch (Exception ex)
                {
                    errorMessages.AppendLine($"Error relaying email to domain {domain}: {ex.Message}");
                    Console.WriteLine($"Error relaying email to domain {domain}: {ex.Message}");
                    //allEmailsSent = false;
                    continue;
                }
            }
            return;
        }

        
        
        private SmtpServer.Protocol.SmtpReplyCode MapSmtpStatusCode(SmtpStatusCode statusCode)
        {
            // Map MailKit's SmtpStatusCode to SmtpServer's SmtpReplyCode
            switch (statusCode)
            {
                case SmtpStatusCode.ServiceReady:
                    return SmtpServer.Protocol.SmtpReplyCode.ServiceReady;
                case SmtpStatusCode.Ok:
                    return SmtpServer.Protocol.SmtpReplyCode.Ok;
                case SmtpStatusCode.SyntaxError:
                    return SmtpServer.Protocol.SmtpReplyCode.SyntaxError;
                case SmtpStatusCode.CommandNotImplemented:
                    return SmtpServer.Protocol.SmtpReplyCode.CommandNotImplemented;
                case SmtpStatusCode.MailboxUnavailable:
                    return SmtpServer.Protocol.SmtpReplyCode.MailboxUnavailable;
                case SmtpStatusCode.TransactionFailed:
                    return SmtpServer.Protocol.SmtpReplyCode.TransactionFailed;
                default:
                    return SmtpServer.Protocol.SmtpReplyCode.TransactionFailed; // Default fallback
            }
        }
        private static readonly Dictionary<string, string> MxRecordCache = new Dictionary<string, string>();
        
        private async Task<string> GetMxRecordAsync(string domain)
        {
            if (MxRecordCache.TryGetValue(domain, out var mxRecord))
            {
                return mxRecord;
            }

            var lookup = new LookupClient();
            var mxRecords = await lookup.QueryAsync(domain, QueryType.MX);

            if (mxRecords.Answers.MxRecords().Any())
            {
                var mx = mxRecords.Answers.MxRecords().OrderBy(m => m.Preference).First().Exchange;
                MxRecordCache[domain] = mx;
                return mx;
            }

            return "";
        }
        private async Task<bool> ConnectWithRetryAsync(SmtpClient smtpClient, string mxRecord, int maxRetries = 3)
        {
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    await smtpClient.ConnectAsync(mxRecord, 25, SecureSocketOptions.StartTls);
                    return true;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"Attempt {attempt} to connect to {mxRecord} failed: {ex.Message}");
                    if (attempt == maxRetries)
                    {
                        _logger.LogError($"Failed to connect to {mxRecord} after {maxRetries} attempts.");
                        return false;
                    }
                    await Task.Delay(1000 * attempt); // Wait before retrying
                }
            }
            return false;
        }
        // Fix for the CS1061 error: Replace the incorrect usage of 'Content' with the correct way to access the file content in 'IFormFile'.

        // Updated code in the BuildRawEmail method:
        private string BuildRawEmail(DynamicMailRequest emailRequest)
        {
            var message = new MimeMessage();

            // From
            message.From.Add(new MailboxAddress(emailRequest.SenderName?.ToString(), emailRequest.Sender));

            // To Recipients
            if (emailRequest.Recipient != null)
            {
                foreach (var recipient in emailRequest.Recipient)
                {
                    message.To.Add(new MailboxAddress("", recipient));
                }
            }

            // CC Recipients
            if (emailRequest.ccRecipient != null)
            {
                foreach (var ccRecipient in emailRequest.ccRecipient)
                {
                    message.Cc.Add(new MailboxAddress("", ccRecipient));
                }
            }

            // BCC Recipients
            if (emailRequest.bccRecipient != null)
            {
                foreach (var bccRecipient in emailRequest.bccRecipient)
                {
                    message.Bcc.Add(new MailboxAddress("", bccRecipient));
                }
            }

            // Subject
            message.Subject = emailRequest.Subject;

            // Body and Attachments
            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = emailRequest.Body
            };

            // Add attachments if they exist
            if (emailRequest.Attachments != null && emailRequest.Attachments.Any())
            {
                foreach (var attachment in emailRequest.Attachments)
                {
                    if (attachment.Length > 0) // Check if the file has content
                    {
                        using (var stream = attachment.OpenReadStream())
                        {
                            var memoryStream = new MemoryStream();
                            stream.CopyTo(memoryStream);
                            bodyBuilder.Attachments.Add(attachment.FileName, memoryStream.ToArray(), ContentType.Parse(attachment.ContentType ?? "application/octet-stream"));
                        }
                    }
                }
            }

            message.Body = bodyBuilder.ToMessageBody();

            using (var stream = new MemoryStream())
            {
                message.WriteTo(stream);
                return Encoding.ASCII.GetString(stream.ToArray());
            }
        }
        private MimeMessage ParseMimeMessage(string? senderName, string? senderEmail, List<dynamic>? recipients, List<dynamic>? ccRecipients, string rawMessage)
        {
            var message = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(rawMessage)));

            // Set the sender
            message.From.Add(new MailboxAddress(senderName, senderEmail));

            // set the Server details
            if (senderEmail != null)
            {
                var domainId = new System.Net.Mail.MailAddress(senderEmail).Host;
                message.MessageId = $"<{Guid.NewGuid().ToString()}@{domainId}>";
            }
            
            return message;
        }












        // some old codes

        public async Task<DataResult<DynamicMailRequest>> oldSendDynamicEmailAsync(DynamicMailRequest emailRequest)
        {
            DataResult<DynamicMailRequest> result = new DataResult<DynamicMailRequest>();

            try
            {
                // Create the MimeMessage
                var mailMessage = new MimeMessage();
                mailMessage.From.Add(new MailboxAddress(emailRequest.SenderName?.ToString(), emailRequest.Sender));

                // Add recipients
                if (emailRequest.Recipient != null && emailRequest.Recipient.Any())
                {
                    foreach (var recipient in emailRequest.Recipient)
                    {
                        mailMessage.To.Add(new MailboxAddress("", recipient));
                    }
                }

                // Add CC recipients (if any)
                if (emailRequest.ccRecipient != null && emailRequest.ccRecipient.Any())
                {
                    foreach (var ccRecipient in emailRequest.ccRecipient)
                    {
                        mailMessage.Cc.Add(new MailboxAddress("", ccRecipient));
                    }
                }

                // Add BCC recipients (if any)
                if (emailRequest.bccRecipient != null && emailRequest.bccRecipient.Any())
                {
                    foreach (var bccRecipient in emailRequest.bccRecipient)
                    {
                        mailMessage.Bcc.Add(new MailboxAddress("", bccRecipient));
                    }
                }

                // Add message Id here.
                //if(emailRequest.Sender != null)
                //{
                //    var domainAddress = new System.Net.Mail.MailAddress(emailRequest.Sender);
                //    var domain = domainAddress.Host;
                //    mailMessage.MessageId = $"<{Guid.NewGuid().ToString()}@{domain}>";
                //}


                // Set subject and body
                mailMessage.Subject = emailRequest.Subject;
                mailMessage.Body = new TextPart("plain")
                {
                    Text = emailRequest.Body
                };

                var relayResult = await OldDynamicRelayEmailAsync(mailMessage);

                if (relayResult.IsSuccess)
                {
                    result.IsSuccess = true;
                    result.Message = "Email relayed successfully.";
                    result.Data = new List<DynamicMailRequest> { emailRequest }; // Wrap in a list
                }
                else
                {
                    result.IsSuccess = false;
                    result.Message = relayResult.Message;
                }
                return result;
            }
            catch (Exception ex)
            {
                // Handle exceptions and set the result
                result.IsSuccess = false;
                result.Message = $"Failed to send email: {ex.Message}";
            }

            return result;
        }
        private async Task<DataResult> OldDynamicRelayEmailAsync(MimeMessage message)
        {
            DataResult result = new DataResult();
            StringBuilder errorMessages = new StringBuilder();
            bool allEmailsSent = true;

            try
            {
                // Extract all recipients (To, Cc, Bcc)
                var allRecipients = message.To.Mailboxes.Select(m => new { Type = "To", Mailbox = m })
                    .Concat(message.Cc.Mailboxes.Select(m => new { Type = "Cc", Mailbox = m }))
                    .Concat(message.Bcc.Mailboxes.Select(m => new { Type = "Bcc", Mailbox = m }))
                    .ToList();

                // List to store valid recipients
                var validRecipients = new List<(string Type, MailboxAddress Mailbox)>();

                // Validate each recipient
                foreach (var recipient in allRecipients)
                {
                    try
                    {
                        var domain = recipient.Mailbox.Address.Split('@')[1]; // Extract domain from email
                        var mxRecord = await GetMxRecordAsync(domain);

                        if (mxRecord != null)
                        {
                            using (var smtpClient = new SmtpClient())
                            {
                                if (await ConnectWithRetryAsync(smtpClient, mxRecord))
                                {
                                    // Create a test message for validation
                                    var testMessage = new MimeMessage();
                                    testMessage.From.Add(message.From.Mailboxes.First());
                                    testMessage.To.Add(new MailboxAddress(recipient.Mailbox.Name, recipient.Mailbox.Address));
                                    testMessage.Subject = "Test Email";
                                    testMessage.Body = new TextPart("plain") { Text = "This is a test email." };

                                    // Attempt to send the test email
                                    await smtpClient.SendAsync(testMessage);
                                    await smtpClient.DisconnectAsync(true);

                                    // If no exception is thrown, the recipient is valid
                                    validRecipients.Add((recipient.Type, recipient.Mailbox));
                                }
                                else
                                {
                                    errorMessages.AppendLine($"Failed to connect to {mxRecord} for domain {domain}.");
                                    allEmailsSent = false;
                                }
                            }
                        }
                        else
                        {
                            errorMessages.AppendLine($"No MX records found for domain: {domain}");
                            allEmailsSent = false;
                        }
                    }
                    catch (SmtpCommandException ex) when (ex.StatusCode == SmtpStatusCode.MailboxUnavailable)
                    {
                        // Log invalid recipient
                        errorMessages.AppendLine($"Invalid recipient: {recipient.Mailbox.Address}. Error: {ex.Message}");
                        allEmailsSent = false;
                    }
                    catch (Exception ex)
                    {
                        // Log other unexpected errors
                        errorMessages.AppendLine($"Error validating recipient {recipient.Mailbox.Address}: {ex.Message}");
                        allEmailsSent = false;
                    }
                }

                // Send the email in bulk to valid recipients
                if (validRecipients.Any())
                {
                    var validRecipientsByDomain = validRecipients
                        .GroupBy(r => r.Mailbox.Address.Split('@')[1])
                        .ToList();

                    foreach (var domainGroup in validRecipientsByDomain)
                    {
                        var domain = domainGroup.Key;
                        var mxRecord = await GetMxRecordAsync(domain);

                        if (mxRecord != null)
                        {
                            using (var smtpClient = new SmtpClient())
                            {
                                if (await ConnectWithRetryAsync(smtpClient, mxRecord))
                                {
                                    var bulkMessage = new MimeMessage();
                                    bulkMessage.From.Add(message.From.Mailboxes.First());
                                    bulkMessage.Subject = message.Subject;
                                    bulkMessage.Body = message.Body;

                                    foreach (var recipient in domainGroup)
                                    {
                                        switch (recipient.Type)
                                        {
                                            case "To":
                                                bulkMessage.To.Add(recipient.Mailbox);
                                                break;
                                            case "Cc":
                                                bulkMessage.Cc.Add(recipient.Mailbox);
                                                break;
                                            case "Bcc":
                                                bulkMessage.Bcc.Add(recipient.Mailbox);
                                                break;
                                        }
                                    }

                                    // Set a unique message ID
                                    var senderAddress = bulkMessage.From.Mailboxes.FirstOrDefault()?.Address;
                                    if (!string.IsNullOrEmpty(senderAddress))
                                    {
                                        var domainid = new System.Net.Mail.MailAddress(senderAddress).Host;
                                        bulkMessage.MessageId = $"<{Guid.NewGuid().ToString()}@{domainid}>";
                                    }

                                    // Send the bulk email
                                    await smtpClient.SendAsync(bulkMessage);
                                    await smtpClient.DisconnectAsync(true);
                                }
                                else
                                {
                                    errorMessages.AppendLine($"Failed to connect to {mxRecord} for domain {domain}.");
                                    allEmailsSent = false;
                                }
                            }
                        }
                        else
                        {
                            errorMessages.AppendLine($"No MX records found for domain: {domain}");
                            allEmailsSent = false;
                        }
                    }
                }
                else
                {
                    errorMessages.AppendLine("No valid recipients found.");
                    allEmailsSent = false;
                }

                if (allEmailsSent)
                {
                    result.IsSuccess = true;
                    result.Message = "All emails sent successfully!";
                }
                else
                {
                    result.IsSuccess = false;
                    result.Message = $"Some emails failed to send. Errors: {errorMessages}";
                }

                return result;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"Unexpected error relaying email: {ex.Message}";
                return result;
            }
        }


    }
}
