using MailKit.Net.Smtp;
using MimeKit;
using static GPTMailServer.Models.Helper;
using System.Text;
using DnsClient;
using MailKit.Security;
using GPTMailServer.Models;

namespace GPTMailServer.Services
{
    public class RelayEmail
    {
        private readonly ILogger<SendMail> _logger;
        private readonly SmtpRelayServer _relayServer;
        public RelayEmail(ILogger<SendMail> logger, SmtpRelayServer relayServer)
        {
            _logger = logger;
            _relayServer = relayServer;
        }
        public async Task<DataResult<DynamicMailRequest>> SendEmailAsyc(DynamicMailRequest emailRequest)
        {
            var rawMessage = BuildRawEmail(emailRequest);

            //await _relayServer.RelayEmailAsync(emailRequest.Sender, emailRequest.bccRecipient, rawMessage);

            var senderName = Convert.ToString(emailRequest.SenderName);
            await _relayServer.RelayEmailAsync
                (senderName, emailRequest.Sender, emailRequest.Recipient, emailRequest.ccRecipient,
                emailRequest.bccRecipient, rawMessage);

            return new DataResult<DynamicMailRequest>
            {
                IsSuccess = true,
                Message = "Bulk email sent successfully",
                //Data = emailRequest
            };
        }

        private string BuildRawEmail(DynamicMailRequest emailRequest)
        {
            var message = new MimeMessage();


            message.From.Add(new MailboxAddress(emailRequest.SenderName.ToString(), emailRequest.Sender));
            //message.From.Add(new MailboxAddress(emailRequest.SenderName, emailRequest.Sender));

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

            // Body
            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = emailRequest.Body
            };

            message.Body = bodyBuilder.ToMessageBody();

            using (var stream = new MemoryStream())
            {
                message.WriteTo(stream);
                return Encoding.ASCII.GetString(stream.ToArray());
            }
        }



    }
}
