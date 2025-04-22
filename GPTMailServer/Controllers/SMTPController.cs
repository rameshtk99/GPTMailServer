using System.ComponentModel.DataAnnotations;
using System.Management;
using System.Net;
using System.Text;
using GPTMailServer.Data.Repo;
using GPTMailServer.Models;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Send;
using Microsoft.AspNetCore.Mvc;


namespace GPTMailServer.Controllers
{
    [Route("api/mail")]
    [ApiController]
    public class SMTPController : ControllerBase
    {

        private readonly ILogger<SMTPController> _logger;
        private readonly MailDataValidation _validate;
        private readonly IConfiguration _config;
        private readonly ReceiveMailInbox _mailInbox;
        private readonly AccountService _accService;
        public SMTPController(ILogger<SMTPController> logger, MailDataValidation validate, IConfiguration config, ReceiveMailInbox mailInbox, AccountService accService)
        {
            _logger = logger;
            _validate = validate;
            _config = config;
            _mailInbox = mailInbox;
            _accService = accService;
        }

        private bool IsAuthorized(HttpContext context)
        {
            if (!context.Request.Headers.ContainsKey("Authorization"))
                return false;

            var authHeader = context.Request.Headers["Authorization"].ToString();
            if (!authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                return false;

            var encodedUsernamePassword = authHeader.Substring("Basic ".Length).Trim();
            var decodedUsernamePassword = Encoding.UTF8.GetString(Convert.FromBase64String(encodedUsernamePassword));
            var credentials = decodedUsernamePassword.Split(':', 2);

            if (credentials.Length != 2)
                return false;
            
            var result = _validate.CheckCredentials(credentials[0], credentials[1]);
            if (result.Result == true)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        [HttpPost("sendmail")]
        public async Task<IActionResult> SendMailAsync([FromBody] EmailRequest emailRequest)
        {
            if (!IsAuthorized(HttpContext))
            {
                return Unauthorized("Unauthorized Access.");
            }
            if (emailRequest == null)
            {
                return BadRequest("Invalid email request data.");
            }

            bool hasValidEmail = emailRequest.Recipient?.Any(recipient =>
                        !string.IsNullOrWhiteSpace(recipient) && new EmailAddressAttribute().IsValid(recipient)) == true
                    || emailRequest.ccRecipient?.Any(ccRecipient =>
                        !string.IsNullOrWhiteSpace(ccRecipient) && new EmailAddressAttribute().IsValid(ccRecipient)) == true
                    || emailRequest.bccRecipient?.Any(bccRecipient =>
                        !string.IsNullOrWhiteSpace(bccRecipient) && new EmailAddressAttribute().IsValid(bccRecipient)) == true;
            if (!hasValidEmail)
            {
                return BadRequest("Invalid Receiver Email Address.");
            }
            try
            {
                // Call the SendEmailAsync method
                //var result = await _sendMail.SendEmailAsync(emailRequest);
                var result = await _validate.ValidateMailDataAsync(emailRequest);
                if (result.IsSuccess)
                {
                    //var recipients = emailRequest.Recipient ?? new List<string>();
                    var recipients = (emailRequest.Recipient ?? Enumerable.Empty<string>())
                    .Concat(emailRequest.ccRecipient ?? Enumerable.Empty<string>())
                    .Concat(emailRequest.bccRecipient ?? Enumerable.Empty<string>())
                    .ToList();
                    _logger.LogInformation($"Email sent to {string.Join(", ", recipients)} successfully.");
                    return Ok($"Email sent to {string.Join(", ", recipients)} successfully.");
                }
                else
                {
                    _logger.LogError($"Failed to send email: {result.Message}");
                    return StatusCode(500, $"Failed to send email: {result.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"General Error: {ex.Message}");
                return StatusCode(500, $"Error Sending Mail: {ex.Message}");
            }
        }

        [HttpPost("sendSingleMail")]
        public async Task<IActionResult> SendSingleMailAsync([FromBody] SingleMailRequest emailRequest)
        {
            if (!IsAuthorized(HttpContext))
            {
                return Unauthorized("Unauthorized Access.");
            }
            if (emailRequest == null)
            {
                return BadRequest("Invalid email request data.");
            }

            new SingleMailRequest
            {
                Sender = emailRequest.Sender?.ToString(),
                Recipient = emailRequest.Recipient?.ToString(),
                SenderName = emailRequest.Sender?.ToString(),
                ccRecipient = emailRequest.ccRecipient?.ToString(),
                bccRecipient = emailRequest.bccRecipient?.ToString(),
                Subject = emailRequest.Subject?.ToString(),
                Body = emailRequest.Body?.ToString()
            };

            if (emailRequest.Sender == null)
            {
                var configDetails= _config.GetSection("SMTP");
                var senderid = configDetails["DefaultSenderId"];
                emailRequest.Sender = senderid;
            }

            bool hasValidEmail = !string.IsNullOrWhiteSpace(emailRequest.Recipient) && new EmailAddressAttribute().IsValid(emailRequest.Recipient)
                  || !string.IsNullOrWhiteSpace(emailRequest.ccRecipient) && new EmailAddressAttribute().IsValid(emailRequest.ccRecipient)
                  || !string.IsNullOrWhiteSpace(emailRequest.bccRecipient) && new EmailAddressAttribute().IsValid(emailRequest.bccRecipient);

            if (!hasValidEmail)
            {
                return BadRequest("Invalid Receiver Email Address.");
            }

            bool hasValidData = !string.IsNullOrWhiteSpace(emailRequest.Subject) || !string.IsNullOrWhiteSpace(emailRequest.Body);
            if (!hasValidData) 
            {
                return BadRequest("Blank Data can not be sent. Subject or Body message required.");
            }

            if (emailRequest.SenderName == null)
            {
                emailRequest.SenderName = "";
            }
            if (emailRequest.Subject == null)
            {
                emailRequest.Subject = "";
            }
            if (emailRequest.Body == null)
            {
                emailRequest.Body = "";
            }

            try
            {
                var result = await _validate.SendSingleMail(emailRequest);
                if (result.IsSuccess)
                {
                    _logger.LogInformation($"Email sent to {emailRequest.Recipient} successfully.");
                    return Ok($"Email sent to {emailRequest.Recipient} successfully.");
                }
                else
                {
                    _logger.LogError($"Failed to send email: {result.Message}");
                    return StatusCode(500, $"Failed to send email: {result.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"General Error: {ex.Message}");
                return StatusCode(500, $"Error Sending Mail: {ex.Message}");
            }
        }

        [HttpPost("sendDynamicMail")]
        public async Task<IActionResult> SendDynamicMailAsync([FromBody] DynamicMailRequest emailRequest)
        {
            if (!IsAuthorized(HttpContext))
            {
                return Unauthorized("Unauthorized Access.");
            }
            if (emailRequest == null)
            {
                return BadRequest("Invalid email request data.");
            }

            new DynamicMailRequest
            {
                Sender = emailRequest.Sender?.ToString(),
                Recipient = emailRequest.Recipient?.ToList(),
                SenderName = emailRequest.Sender?.ToString(),
                ccRecipient = emailRequest.ccRecipient?.ToList(),
                bccRecipient = emailRequest.bccRecipient?.ToList(),
                Subject = emailRequest.Subject?.ToString(),
                Body = emailRequest.Body?.ToString()
            };

            if (string.IsNullOrEmpty(emailRequest.Sender))
            {
                var configDetails = _config.GetSection("SMTP");
                var senderid = configDetails["DefaultSenderId"];
                emailRequest.Sender = senderid;
            }

            bool hasValidEmail = (emailRequest.Recipient != null && emailRequest.Recipient.Any(r => new EmailAddressAttribute().IsValid(r)))
                  || (emailRequest.ccRecipient != null && emailRequest.ccRecipient.Any(c => new EmailAddressAttribute().IsValid(c)))
                  || (emailRequest.bccRecipient != null && emailRequest.bccRecipient.Any(b => new EmailAddressAttribute().IsValid(b)));

            if (!hasValidEmail)
            {
                return BadRequest("Invalid Receiver Email Address.");
            }

            bool hasValidData = !string.IsNullOrWhiteSpace(emailRequest.Subject) || !string.IsNullOrWhiteSpace(emailRequest.Body);
            if (!hasValidData)
            {
                return BadRequest("Blank Data can not be sent. Subject or Body message required.");
            }

            if (emailRequest.SenderName == null)
            {
                emailRequest.SenderName = "";
            }
            if (emailRequest.Subject == null)
            {
                emailRequest.Subject = "";
            }
            if (emailRequest.Body == null)
            {
                emailRequest.Body = "";
            }

            try
            {
                var result = await _validate.ValidateDynamicMailDataAsync(emailRequest);
                if (result.IsSuccess)
                {
                    var recipients = (emailRequest.Recipient ?? Enumerable.Empty<string>())
                    .Concat(emailRequest.ccRecipient ?? Enumerable.Empty<string>())
                    .Concat(emailRequest.bccRecipient ?? Enumerable.Empty<string>())
                    .ToList();
                    _logger.LogInformation($"Email sent to {string.Join(", ", recipients)} successfully.");
                    return Ok($"Email sent to {string.Join(", ", recipients)} successfully.");
                }
                else
                {
                    _logger.LogError($"Failed to send email: {result.Message}");
                    return StatusCode(500, $"Failed to send email: {result.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"General Error: {ex.Message}");
                return StatusCode(500, $"Error Sending Mail: {ex.Message}");
            }
        }

        [HttpPost("inbox")]
        public async Task<IActionResult> Post([FromBody] EmailStorageRequest emailRequest)
        {
            
            
            // Check if request is from localhost
            var remoteIp = HttpContext.Connection.RemoteIpAddress;

            if (remoteIp == null || !(IPAddress.IsLoopback(remoteIp)))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Access denied.");
            }

            if (!IsAuthorized(HttpContext))
            {
                return Unauthorized("Unauthorized Access.");
            }

            try
            {
                // Validate the request
                if (string.IsNullOrEmpty(emailRequest.From))
                    return BadRequest("Sender address is required");

                if (emailRequest.Recipients == null)
                    return BadRequest("At least one recipient is required");

                if (string.IsNullOrEmpty(emailRequest.EmailData))
                    return BadRequest("Email content is required");

                var isvalid = await _accService.isValidEmail(emailRequest.Recipients) ;
                if (!isvalid)
                {
                    return BadRequest("Invalid Receiver Email Address.");
                }

                // Process the email (save to database, etc.)
                var result = await _mailInbox.StoreEmail(emailRequest);

                if (result.IsSuccess == true)
                {
                    return Ok(new { message = "Email stored successfully" });
                }
                else
                {
                    return StatusCode(500, "Failed to store email");
                }
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Internal server error: {ex.Message}");
            }
        }



        // Server info api started from here
        //[HttpGet("SystemInfo")]
        public IActionResult GetSystemInfo()
        {
            var systemInfo = new Dictionary<string, object>
            {
                ["Processor"] = GetCpuInfo(),
                ["RAM"] = GetRamInfo(),
                ["HDD"] = GetHddInfo()
            };

            return Ok(systemInfo);
        }
        private string GetCpuInfo()
        {
            if (!OperatingSystem.IsWindows())
            {
                return "Windows-only feature";
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
                var cpu = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                return cpu?["Name"]?.ToString() ?? "Unknown";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }
        private string GetRamInfo()
        {
            if (!OperatingSystem.IsWindows())
            {
                return "Windows-only feature";
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Capacity FROM Win32_PhysicalMemory");
                var capacities = searcher.Get().Cast<ManagementObject>()
                    .Select(item => Convert.ToUInt64(item["Capacity"] ?? 0UL));

                ulong totalRam = capacities.Aggregate(0UL, (sum, capacity) => sum + capacity);
                return $"{totalRam / (1024UL * 1024UL * 1024UL)} GB";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }
        private List<string> GetHddInfo()
        {
            try
            {
                return DriveInfo.GetDrives()
                    .Where(d => d.IsReady)
                    .Select(d => $"{d.Name} - {d.TotalSize / (1024L * 1024L * 1024L)} GB")
                    .ToList();
            }
            catch (Exception ex)
            {
                return new List<string> { $"Error: {ex.Message}" };
            }
        }
        //serve info api ended here 
    }
}
