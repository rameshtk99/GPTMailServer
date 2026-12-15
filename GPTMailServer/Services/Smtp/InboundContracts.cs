using System.Net;

namespace GPTMailServer.Services.Smtp
{
    public enum RecipientCheck
    {
        Accept,
        NotLocalDomain,
        UnknownUser,
        TemporaryFailure
    }

    public enum DeliveryOutcome
    {
        Accepted,
        TemporaryFailure,
        Rejected
    }

    /// <summary>What the SMTP session knows about one incoming message.</summary>
    public sealed class SmtpEnvelope
    {
        public required IPAddress ClientAddress { get; init; }
        public string HeloName { get; set; } = string.Empty;
        public string MailFrom { get; set; } = string.Empty;
        public List<string> Recipients { get; } = new();
        public SpfResult Spf { get; set; } = SpfResult.None;
        public bool Secure { get; set; }
    }

    /// <summary>Stores mail that the built-in SMTP server accepted. Implemented by InboundMailStore.</summary>
    public interface IInboundMailHandler
    {
        Task<RecipientCheck> CheckRecipientAsync(string address, CancellationToken cancellationToken);

        /// <summary>Stores the message for every local recipient. The raw bytes already carry the Received headers.</summary>
        Task<DeliveryOutcome> DeliverAsync(SmtpEnvelope envelope, byte[] rawMessage, CancellationToken cancellationToken);
    }
}
