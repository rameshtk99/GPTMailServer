using System.Net;
using System.Text;
using GPTMailServer.Models;
using GPTMailServer.Options;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Security;
using GPTMailServer.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GPTMailServer.Controllers
{
    /// <summary>
    /// The mail API used by other applications. Routes and request shapes are unchanged from the earlier version.
    /// Calls need either HTTP Basic credentials that match MailApi:Username and MailApi:Password (server-wide), or a
    /// client's API key from Master Settings in the X-Api-Key header (or "Authorization: Bearer"), which may only send
    /// from that client's own domains.
    /// </summary>
    [Route("api/mail")]
    [ApiController]
    [IgnoreAntiforgeryToken]
    [EnableRateLimiting(RateLimitPolicies.Api)]
    public class SMTPController : ControllerBase
    {
        private readonly ApiCredentialValidator _credentials;
        private readonly OutgoingMailService _outgoing;
        private readonly InboundMailStore _inbound;
        private readonly Data.Repositories.AccountRepository _accounts;
        private readonly Data.Repositories.MasterSettingsRepository _master;
        private readonly SmtpOptions _smtp;
        private readonly ILogger<SMTPController> _logger;

        public SMTPController(
            ApiCredentialValidator credentials,
            OutgoingMailService outgoing,
            InboundMailStore inbound,
            Data.Repositories.AccountRepository accounts,
            Data.Repositories.MasterSettingsRepository master,
            IOptions<SmtpOptions> smtp,
            ILogger<SMTPController> logger)
        {
            _credentials = credentials;
            _outgoing = outgoing;
            _inbound = inbound;
            _accounts = accounts;
            _master = master;
            _smtp = smtp.Value;
            _logger = logger;
        }

        [HttpPost("sendmail")]
        public Task<IActionResult> SendMailAsync([FromBody] EmailRequest request, CancellationToken ct)
        {
            return SendAsync(request.Sender, request.SenderName, request.Recipient, request.ccRecipient, request.bccRecipient,
                request.Subject, request.Body, null, ct);
        }

        [HttpPost("sendSingleMail")]
        public Task<IActionResult> SendSingleMailAsync([FromBody] SingleMailRequest request, CancellationToken ct)
        {
            return SendAsync(request.Sender, request.SenderName, One(request.Recipient), One(request.ccRecipient), One(request.bccRecipient),
                request.Subject, request.Body, null, ct);
        }

        [HttpPost("sendDynamicMail")]
        [Consumes("application/json")]
        public Task<IActionResult> SendDynamicMailAsync([FromBody] DynamicMailRequest request, CancellationToken ct)
        {
            return SendAsync(request.Sender, request.SenderName?.ToString(), request.Recipient, request.ccRecipient, request.bccRecipient,
                request.Subject, request.Body, null, ct);
        }

        /// <summary>Same as sendDynamicMail, sent as multipart/form-data so files can be attached.</summary>
        [HttpPost("sendDynamicMail")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(30 * 1024 * 1024)]
        public Task<IActionResult> SendDynamicMailFormAsync([FromForm] DynamicMailForm request, CancellationToken ct)
        {
            return SendAsync(request.Sender, request.SenderName, Split(request.Recipient), Split(request.ccRecipient), Split(request.bccRecipient),
                request.Subject, request.Body, request.Attachments, ct);
        }

        /// <summary>
        /// Stores a raw message for local recipients. Kept for compatibility; the built-in SMTP server no longer needs it.
        /// Only callers on this machine with valid API credentials may use it.
        /// </summary>
        [HttpPost("inbox")]
        public async Task<IActionResult> Post([FromBody] EmailStorageRequest request, CancellationToken ct)
        {
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            if (remoteIp == null || !IPAddress.IsLoopback(remoteIp))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Access denied.");
            }

            if (!_credentials.IsAuthorized(Request.Headers.Authorization))
            {
                return Unauthorized("Unauthorized Access.");
            }

            if (string.IsNullOrWhiteSpace(request.From))
                return BadRequest("Sender address is required");
            if (string.IsNullOrWhiteSpace(request.Recipients))
                return BadRequest("At least one recipient is required");
            if (string.IsNullOrWhiteSpace(request.EmailData))
                return BadRequest("Email content is required");

            var recipients = request.Recipients.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (recipients.Any(r => !Services.Smtp.SmtpSession.IsValidMailbox(r)))
                return BadRequest("Invalid Receiver Email Address.");

            try
            {
                var result = await _inbound.DeliverToLocalAsync(recipients, Encoding.UTF8.GetBytes(request.EmailData), request.From, spam: false, ct);
                return result.Delivered.Count > 0
                    ? Ok(new { message = "Email stored successfully" })
                    : StatusCode(500, "Failed to store email");
            }
            catch (FormatException)
            {
                return BadRequest("Email content is not a valid message.");
            }
        }

        private async Task<IActionResult> SendAsync(
            string? sender, string? senderName, List<string>? to, List<string>? cc, List<string>? bcc,
            string? subject, string? body, List<IFormFile>? files, CancellationToken ct)
        {
            var serverWide = _credentials.IsAuthorized(Request.Headers.Authorization);
            long? clientId = null;
            if (!serverWide)
            {
                var apiKey = ReadApiKey();
                clientId = apiKey == null ? null : await _master.FindClientForApiKeyAsync(Services.Admin.MasterSettingsService.HashApiKey(apiKey), ct);
                if (clientId == null)
                {
                    return Unauthorized("Unauthorized Access.");
                }
            }

            // A client's key must name its sender; the server's default sender belongs to no client.
            var from = string.IsNullOrWhiteSpace(sender) ? (serverWide ? _smtp.DefaultSenderId : null) : sender.Trim();
            if (string.IsNullOrWhiteSpace(from) || !Services.Smtp.SmtpSession.IsValidMailbox(from))
            {
                return BadRequest("Invalid Sender Email Address.");
            }

            if (clientId.HasValue && !await _master.ClientOwnsActiveDomainAsync(clientId.Value, LocalDomainService.DomainOf(from), ct))
            {
                return StatusCode(StatusCodes.Status403Forbidden, "This API key may only send from its own client's domains.");
            }

            if (!TryAddresses(to, out var toList) || !TryAddresses(cc, out var ccList) || !TryAddresses(bcc, out var bccList)
                || toList.Count + ccList.Count + bccList.Count == 0)
            {
                return BadRequest("Invalid Receiver Email Address.");
            }

            if (string.IsNullOrWhiteSpace(subject) && string.IsNullOrWhiteSpace(body))
            {
                return BadRequest("Blank Data can not be sent. Subject or Body message required.");
            }

            var senderUser = await _accounts.FindActiveByEmailAsync(from, ct);
            var isHtml = body != null && body.Contains('<') && body.Contains('>');
            var html = isHtml ? HtmlText.SanitizeComposeHtml(body) : null;

            try
            {
                var result = await _outgoing.SendAsync(new OutgoingMail
                {
                    SenderUserId = senderUser?.mailuserid,
                    From = new MailboxAddress(string.IsNullOrWhiteSpace(senderName) ? senderUser?.fullname ?? string.Empty : senderName.Trim(), from),
                    To = toList,
                    Cc = ccList,
                    Bcc = bccList,
                    Subject = subject?.Trim(),
                    HtmlBody = html,
                    TextBody = isHtml ? null : body ?? string.Empty,
                    Attachments = (files ?? new List<IFormFile>()).Where(f => f.Length > 0).Select(f => new OutgoingAttachment
                    {
                        FileName = f.FileName,
                        ContentType = string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType,
                        OpenAsync = _ => Task.FromResult(f.OpenReadStream())
                    }).ToList()
                }, ct);

                if (!result.Success)
                {
                    return BadRequest(result.Error);
                }

                var all = toList.Concat(ccList).Concat(bccList).Select(a => a.Address);
                return Ok($"Email sent to {string.Join(", ", all)} successfully.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "API send failed");
                return StatusCode(500, "Error Sending Mail. See the server log for details.");
            }
        }

        /// <summary>A client API key from X-Api-Key or "Authorization: Bearer", or null when none was sent.</summary>
        private string? ReadApiKey()
        {
            string? value = Request.Headers["X-Api-Key"];
            if (string.IsNullOrWhiteSpace(value))
            {
                var auth = Request.Headers.Authorization.ToString();
                if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    value = auth[7..];
                }
            }

            value = value?.Trim();
            return string.IsNullOrEmpty(value) || value.Length > 200 || !value.StartsWith(Services.Admin.MasterSettingsService.ApiKeyPrefix, StringComparison.Ordinal)
                ? null
                : value;
        }

        private static bool TryAddresses(List<string>? input, out List<MailboxAddress> result)
        {
            var list = new List<MailboxAddress>();
            result = list;
            foreach (var value in input ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                if (!MailboxService.TryParseAddresses(value, out var parsed, out _))
                {
                    return false;
                }

                list.AddRange(parsed.Where(p => !list.Any(r => r.Address.Equals(p.Address, StringComparison.OrdinalIgnoreCase))));
            }

            return true;
        }

        private static List<string>? One(string? value) => string.IsNullOrWhiteSpace(value) ? null : new List<string> { value };

        private static List<string>? Split(List<string>? values) => values;
    }

    /// <summary>Form-data version of DynamicMailRequest. Repeat a field (or separate with commas) for several recipients.</summary>
    public class DynamicMailForm
    {
        public string? Sender { get; set; }
        public string? SenderName { get; set; }
        public List<string>? Recipient { get; set; }
        public List<string>? ccRecipient { get; set; }
        public List<string>? bccRecipient { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public List<IFormFile>? Attachments { get; set; }
    }
}
