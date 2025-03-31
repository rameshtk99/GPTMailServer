using System.Net;
using System.Net.Sockets;
using System.Text;
using DnsClient;
using MimeKit;
using MailKit.Net.Smtp;
using System.Threading;
using GPTMailServer.Models;
using MailKit.Security;
using Org.BouncyCastle.Cms;


namespace GPTMailServer.Services
{
    public class SmtpRelayServer
    {
        private readonly int _port;

        public SmtpRelayServer(int port = 25)
        {
            _port = port;
        }

        public async Task StartAsync()
        {
            var listener = new TcpListener(IPAddress.Any, _port);
            listener.Start();

            Console.WriteLine($"SMTP Relay Server listening on port {_port}...");

            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = HandleClientAsync(client); // Fire and forget
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true };

            Console.WriteLine("Client connected.");

            string sender = null;
            var recipients = new List<string>();
            var dataBuilder = new StringBuilder();

            bool isDataMode = false;

            // Send initial greeting
            await writer.WriteLineAsync("220 GPTMailServer ESMTP Service Ready");

            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line == null) break;

                Console.WriteLine($">> {line}");

                if (line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250 Hello");
                }
                else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase))
                {
                    sender = line.Substring("MAIL FROM:".Length).Trim('<', '>', ' ');
                    await writer.WriteLineAsync("250 OK");
                }
                else if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                {
                    var recipient = line.Substring("RCPT TO:".Length).Trim('<', '>', ' ');
                    recipients.Add(recipient);
                    await writer.WriteLineAsync("250 OK");
                }
                else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    isDataMode = true;
                    await writer.WriteLineAsync("354 Start mail input; end with <CRLF>.<CRLF>");
                }
                else if (isDataMode)
                {
                    if (line == ".")
                    {
                        isDataMode = false;

                        // Here you would relay the message!
                        Console.WriteLine("Received message data. Ready to relay...");

                        // Example relay method call (you'll implement this later)
                        //await oRelayEmailAsync(sender, recipients, dataBuilder.ToString());

                        await writer.WriteLineAsync("250 OK: Message received");
                        sender = null;
                        recipients.Clear();
                        dataBuilder.Clear();
                    }
                    else
                    {
                        dataBuilder.AppendLine(line);
                    }
                }
                else if (line.Equals("QUIT", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync("502 Command not implemented");
                }
            }

            Console.WriteLine("Client disconnected.");
        }

        public async Task RelayEmailAsync(  string senderName, string senderEmail, List<string> recipients, List<string> ccRecipients, List<string> bccRecipients, string rawMessage)
        {
            // Combine all recipients and group by domain
            var allRecipients = recipients
                .Select(m => new { Type = "To", Mailbox = new { Address = m, Domain = m.Split('@')[1] } })
                .Concat(ccRecipients.Select(m => new { Type = "Cc", Mailbox = new { Address = m, Domain = m.Split('@')[1] } }))
                .Concat(bccRecipients.Select(m => new { Type = "Bcc", Mailbox = new { Address = m, Domain = m.Split('@')[1] } }))
                .GroupBy(m => m.Mailbox.Domain)
                .ToList();

            bool allEmailsSent = true;
            StringBuilder errorMessages = new StringBuilder();

            // Parse a clean message once (with To/Cc, and no Bcc)
            var message = ParseMimeMessage(senderName, senderEmail, new List<dynamic> { recipients }, new List<dynamic> { ccRecipients }, rawMessage);
            // NOTE: Do NOT add Bcc recipients to the headers if you want to hide them.

            foreach (var domainGroup in allRecipients)
            {
                var domain = domainGroup.Key;
                var recipientsInDomain = domainGroup.ToList();

                try
                {
                    var mxRecord = await GetMxRecordAsync(domain);
                    if (mxRecord == null)
                    {
                        errorMessages.AppendLine($"No MX records found for domain: {domain}");
                        allEmailsSent = false;
                        continue;
                    }

                    using (var smtpClient = new MailKit.Net.Smtp.SmtpClient())
                    {
                        if (!await ConnectWithRetryAsync(smtpClient, mxRecord))
                        {
                            errorMessages.AppendLine($"Failed to connect to {mxRecord} for domain {domain}.");
                            allEmailsSent = false;
                            continue;
                        }

                        foreach (var recipient in recipientsInDomain)
                        {
                            try
                            {
                                var envelopeRecipient = new MailboxAddress("", recipient.Mailbox.Address);

                                await smtpClient.SendAsync(
                                message, // MIME message with headers only showing To/Cc
                                new MailboxAddress(senderName, senderEmail), // Envelope sender
                                new List<MailboxAddress> { envelopeRecipient }, // Envelope recipients (RCPT TO)
                                CancellationToken.None
                            );
                                
                             Console.WriteLine($"Email sent to {envelopeRecipient} via {mxRecord}");
                                
                            }
                            catch (Exception ex)
                            {
                                errorMessages.AppendLine($"Failed sending to domain {recipient}");
                                allEmailsSent = false;
                                continue;
                            }
                        }
                        await smtpClient.DisconnectAsync(true);
                    }
                }
                catch (Exception ex)
                {
                    errorMessages.AppendLine($"Error relaying email to domain {domain}: {ex.Message}");
                    allEmailsSent = false;
                }
            }

            if (!allEmailsSent)
            {
                throw new Exception($"Failed to send some emails:\n{errorMessages.ToString()}");
            }
        }

        private MimeMessage ParseMimeMessage(string senderName, string senderEmail, List<dynamic> recipients, List<dynamic> ccRecipients, string rawMessage)
        {
            var message = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(rawMessage)));

            // Set the sender
            message.From.Add(new MailboxAddress(senderName, senderEmail));

            // set the Server details
            var domainId = new System.Net.Mail.MailAddress(senderEmail).Host;
            message.MessageId = $"<{Guid.NewGuid().ToString()}@{domainId}>";

            return message;
        }
         
        private async Task<string> GetMxRecordAsync(string domain)
        {
            try
            {
                // Use a DNS library (e.g., DnsClient.NET) to query MX records
                var lookup = new LookupClient();
                var result = await lookup.QueryAsync(domain, QueryType.MX);

                var mxRecord = result.Answers.MxRecords().OrderBy(x => x.Preference).FirstOrDefault();
                return mxRecord?.Exchange?.Value;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to retrieve MX record for domain {domain}: {ex.Message}");
                return null;
            }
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
                catch (Exception)
                {
                    if (attempt == maxRetries)
                    {
                        return false;
                    }
                    await Task.Delay(1000 * attempt); // Wait before retrying
                }
            }
            return false;
        }
    }
}
