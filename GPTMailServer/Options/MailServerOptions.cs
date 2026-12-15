namespace GPTMailServer.Options
{
    /// <summary>
    /// Settings for the built-in SMTP server ("SMTP" section of appsettings).
    /// Existing keys (Selector, Domain, DefaultSenderId, DKIMEnabled, PrivateKeyLocation) keep their meaning.
    /// </summary>
    public class SmtpOptions
    {
        public const string SectionName = "SMTP";

        /// <summary>Main mail domain served by this server, e.g. smtpmail.cosys.com.np. Also used for DKIM and Message-IDs.</summary>
        public string Domain { get; set; } = string.Empty;

        /// <summary>
        /// Other domains this server hosts, e.g. ["company-a.com", "company-b.com"]. They are added to the
        /// domainlist table at startup. Switching one off is done in that table (isactive = false).
        /// </summary>
        public string[] AdditionalDomains { get; set; } = Array.Empty<string>();

        /// <summary>Public host name announced in the SMTP greeting and Received headers. Defaults to Domain.</summary>
        public string? HostName { get; set; }

        public string? DefaultSenderId { get; set; }

        // DKIM
        public bool DKIMEnabled { get; set; }
        public string Selector { get; set; } = "default";
        public string? PrivateKeyLocation { get; set; }

        /// <summary>
        /// DKIM keys for the other hosted domains: domain name to key file path, e.g. { "company-a.com": "/etc/gptmail/dkim/company-a.com.pem" }.
        /// A domain without a key here sends unsigned mail. The main domain uses PrivateKeyLocation.
        /// </summary>
        public Dictionary<string, string> DkimKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        // Inbound listener
        public bool InboundEnabled { get; set; } = true;
        public string ListenAddress { get; set; } = "0.0.0.0";
        public int InboundPort { get; set; } = 25;
        public int MaxMessageSizeBytes { get; set; } = 25 * 1024 * 1024;
        public int MaxRecipientsPerMessage { get; set; } = 100;
        public int MaxConcurrentSessions { get; set; } = 100;
        public int CommandTimeoutSeconds { get; set; } = 300;

        /// <summary>Optional PFX certificate used for STARTTLS on the inbound listener.</summary>
        public string? CertificatePath { get; set; }
        public string? CertificatePassword { get; set; }

        /// <summary>Off = no check, Tag = record the result in a header, Reject = refuse mail whose SPF result is "fail".</summary>
        public SpfPolicy SpfPolicy { get; set; } = SpfPolicy.Tag;

        public string EffectiveHostName => string.IsNullOrWhiteSpace(HostName) ? Domain : HostName!;
    }

    public enum SpfPolicy
    {
        Off,
        Tag,
        Reject
    }

    /// <summary>Folders for attachments and raw messages ("FileLocation" section).</summary>
    public class StorageOptions
    {
        public const string SectionName = "FileLocation";

        public string? Inbox { get; set; }
        public string? Sent { get; set; }
        public string? Draft { get; set; }
    }

    /// <summary>Credentials for the /api/mail endpoints ("MailApi" section). Never commit real values.</summary>
    public class MailApiOptions
    {
        public const string SectionName = "MailApi";

        public string? Username { get; set; }
        public string? Password { get; set; }
    }

    /// <summary>Who may open Master Settings ("Admin" section).</summary>
    public class AdminOptions
    {
        public const string SectionName = "Admin";

        /// <summary>
        /// Mailbox addresses that are system admins, e.g. ["admin@example.com"]. Read on every request,
        /// so adding or removing an address takes effect without a restart.
        /// </summary>
        public string[] Emails { get; set; } = Array.Empty<string>();

        public bool IsAdmin(string? email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return false;
            }

            var normalized = email.Trim();
            return Emails.Any(e => string.Equals(e?.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Where the keys that encrypt stored DKIM keys and sign-in cookies are kept ("DataProtection" section).</summary>
    public class DataProtectionSettings
    {
        public const string SectionName = "DataProtection";

        /// <summary>Folder for the key ring. Empty means App_Data/keys under the app. Back it up: without it stored DKIM keys cannot be read.</summary>
        public string? KeysFolder { get; set; }
    }

    /// <summary>Outgoing delivery queue settings ("Delivery" section).</summary>
    public class DeliveryOptions
    {
        public const string SectionName = "Delivery";

        public bool Enabled { get; set; } = true;

        /// <summary>Port used to reach remote mail exchangers. Always 25 in production.</summary>
        public int RemotePort { get; set; } = 25;

        public int PollIntervalSeconds { get; set; } = 10;
        public int BatchSize { get; set; } = 20;
        public int ConnectTimeoutSeconds { get; set; } = 60;

        /// <summary>Delay before each retry, in minutes. The message bounces after the last one.</summary>
        public int[] RetryScheduleMinutes { get; set; } = { 1, 5, 15, 30, 60, 120, 240, 480, 960, 1440 };

        /// <summary>Allow delivery to MX hosts that resolve to private/loopback addresses (tests only).</summary>
        public bool AllowPrivateTargets { get; set; }
    }
}
