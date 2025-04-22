using GPTMailServer.Models;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using static GPTMailServer.Models.Helper;



namespace GPTMailServer.Services.Send
{
    public class MailDataValidation
    {
        private readonly SendMail _sendMail;
        public MailDataValidation(SendMail sendMail)
        {
            _sendMail = sendMail;
        }

        public async Task<DataResult<EmailRequest>> ValidateMailDataAsync(EmailRequest emailRequest)
        {
            // Validate Sender
            if (string.IsNullOrWhiteSpace(emailRequest.Sender) || !new EmailAddressAttribute().IsValid(emailRequest.Sender))
            {
                return new DataResult<EmailRequest>
                {
                    IsSuccess = false,
                    Message = "Sender email address is required and must be valid."
                };
            }

            // Validate and clean Recipient list
            if (emailRequest.Recipient == null || !emailRequest.Recipient.Any())
            {
                return new DataResult<EmailRequest>
                {
                    IsSuccess = false,
                    Message = "At least one recipient email address is required."
                };
            }

            emailRequest.Recipient = emailRequest.Recipient
                .Where(recipient => !string.IsNullOrWhiteSpace(recipient) && new EmailAddressAttribute().IsValid(recipient))
                .ToList();

            if (!emailRequest.Recipient.Any())
            {
                return new DataResult<EmailRequest>
                {
                    IsSuccess = false,
                    Message = "No valid recipient email addresses found."
                };
            }

            // Validate and clean CC Recipient list (if provided)
            if (emailRequest.ccRecipient != null)
            {
                emailRequest.ccRecipient = emailRequest.ccRecipient
                    .Where(ccRecipient => !string.IsNullOrWhiteSpace(ccRecipient) && new EmailAddressAttribute().IsValid(ccRecipient))
                    .ToList();
            }

            // Validate and clean BCC Recipient list (if provided)
            if (emailRequest.bccRecipient != null)
            {
                emailRequest.bccRecipient = emailRequest.bccRecipient
                    .Where(bccRecipient => !string.IsNullOrWhiteSpace(bccRecipient) && new EmailAddressAttribute().IsValid(bccRecipient))
                    .ToList();
            }

            // Set default SenderName if null
            if (emailRequest.SenderName == null)
            {
                emailRequest.SenderName = "";
            }

            // Process the email request
            var result = await _sendMail.SendEmailAsync(emailRequest);
            return result;
        }

        public async Task<DataResult<DynamicMailRequest>> ValidateDynamicMailDataAsync(DynamicMailRequest emailRequest)
        {

            //Validate and clean Recipient list
            if (emailRequest.Recipient != null)
            {
                emailRequest.Recipient = emailRequest.Recipient
                .Where(recipient => !string.IsNullOrWhiteSpace(recipient) && new EmailAddressAttribute().IsValid(recipient))
                .ToList();
            }

            // Validate and clean CC Recipient list (if provided)
            if (emailRequest.ccRecipient != null)
            {
                emailRequest.ccRecipient = emailRequest.ccRecipient
                    .Where(ccRecipient => !string.IsNullOrWhiteSpace(ccRecipient) && new EmailAddressAttribute().IsValid(ccRecipient))
                    .ToList();
            }

            // Validate and clean BCC Recipient list (if provided)
            if (emailRequest.bccRecipient != null)
            {
                emailRequest.bccRecipient = emailRequest.bccRecipient
                    .Where(bccRecipient => !string.IsNullOrWhiteSpace(bccRecipient) && new EmailAddressAttribute().IsValid(bccRecipient))
                    .ToList();
            }


            // List all mail list in allRecipients
            var allRecipients = new List<string>();
            if (emailRequest.Recipient != null)
            {
                allRecipients.AddRange(emailRequest.Recipient);
            }
            if (emailRequest.ccRecipient != null)
            {
                allRecipients.AddRange(emailRequest.ccRecipient);
            }
            if (emailRequest.bccRecipient != null)
            {
                allRecipients.AddRange(emailRequest.bccRecipient);
            }


            // Set default SenderName if null
            if (emailRequest.SenderName == null)
            {
                emailRequest.SenderName = "";
            }

            // Process the email request
            //var result = await _sendMail.SendDynamicEmailAsync(emailRequest);
            var result = await _sendMail.SendDynamicEmailAsyc(emailRequest);
            return result;
        }

        public async Task<DataResult<SingleMailRequest>> SendSingleMail(SingleMailRequest emailRequest)
        {
            DataResult<SingleMailRequest> result = new DataResult<SingleMailRequest>();
            try
            {
                var sendResult = await _sendMail.SendSingleEmailAsync(emailRequest);
                return sendResult;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"Failed to send email: {ex.Message}";
                return result;
            }
        }
        public async Task<bool> CheckCredentials(string user, string pass)
        {
            // Replace with your actual credentials check logic
            var data = await GetAuthenticationAsync();
            var USERNAME = data.Username;
            var PASSWORD = data.Password;
            if (user == USERNAME && pass == PASSWORD)
            {
                return true;
            }
            else
            {
                return false;
            }
            //return user == USERNAME && pass == PASSWORD;

        }

        public async Task<Authentication> GetAuthenticationAsync()
        {
            return await Task.FromResult(new Authentication
            {
                Username = "MailAdmin",
                Password = "C*sys@41#@@PaSS"
            });
        }
    }
}
