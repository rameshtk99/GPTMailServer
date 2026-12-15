using System.Net;
using System.Net.Sockets;
using GPTMailServer.Options;
using GPTMailServer.Services.Smtp;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GPTMailServer.Services.Delivery
{
    public enum RecipientDeliveryState
    {
        Delivered,
        TemporaryFailure,
        PermanentFailure
    }

    public sealed record RecipientDeliveryResult(string Address, RecipientDeliveryState State, string Detail);

    public sealed record DeliveryTarget(string Host, IPAddress Address);

    public interface IMxResolver
    {
        /// <summary>Mail server addresses for a domain in the order to try them. Throws MxLookupException when there is none.</summary>
        Task<IReadOnlyList<DeliveryTarget>> ResolveAsync(string domain, CancellationToken ct);
    }

    public sealed class MxLookupException : Exception
    {
        public MxLookupException(string message, bool permanent) : base(message)
        {
            Permanent = permanent;
        }

        public bool Permanent { get; }
    }

    /// <summary>Finds where to deliver mail for a domain (RFC 5321 section 5.1): MX records by preference, else the domain's own address.</summary>
    public sealed class MxResolver : IMxResolver
    {
        private readonly IDnsQuery _dns;
        private readonly DeliveryOptions _options;

        public MxResolver(IDnsQuery dns, IOptions<DeliveryOptions> options)
        {
            _dns = dns;
            _options = options.Value;
        }

        public async Task<IReadOnlyList<DeliveryTarget>> ResolveAsync(string domain, CancellationToken ct)
        {
            var (status, mx) = await _dns.GetMxAsync(domain, ct);
            if (status == DnsStatus.TemporaryFailure)
            {
                throw new MxLookupException($"DNS lookup for {domain} failed temporarily.", permanent: false);
            }

            List<string> hosts;
            if (status == DnsStatus.Ok && mx.Count > 0)
            {
                // RFC 7505: a single "." MX means the domain accepts no mail.
                if (mx.Count == 1 && (mx[0].Host == "." || mx[0].Host.Length == 0))
                {
                    throw new MxLookupException($"{domain} does not accept mail (null MX).", permanent: true);
                }

                hosts = mx.OrderBy(m => m.Preference).ThenBy(_ => Random.Shared.Next()).Select(m => m.Host).ToList();
            }
            else
            {
                hosts = new List<string> { domain };
            }

            var targets = new List<DeliveryTarget>();
            var anyTemporary = false;
            foreach (var host in hosts.Take(10))
            {
                var (addressStatus, addresses) = await _dns.GetAddressesAsync(host, ct);
                anyTemporary |= addressStatus == DnsStatus.TemporaryFailure;
                foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
                {
                    if (!_options.AllowPrivateTargets && IsPrivate(address))
                    {
                        continue;
                    }

                    targets.Add(new DeliveryTarget(host, address));
                }
            }

            if (targets.Count == 0)
            {
                throw new MxLookupException($"No reachable mail server found for {domain}.", permanent: !anyTemporary && status == DnsStatus.NotFound);
            }

            return targets;
        }

        /// <summary>Blocks delivery to loopback, private and link-local addresses, so DNS cannot point the server at internal machines.</summary>
        internal static bool IsPrivate(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            {
                return true;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = address.GetAddressBytes();
                return b[0] == 10
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254)
                    || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                    || b[0] == 0 || b[0] >= 224;
            }

            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast
                || (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }
    }

    public interface IRemoteDeliveryAgent
    {
        Task<IReadOnlyList<RecipientDeliveryResult>> DeliverAsync(
            string domain, string mailFrom, IReadOnlyList<string> recipients, byte[] rawMessage, CancellationToken ct);
    }

    /// <summary>
    /// Hands a message straight to the recipient domain's own mail server on port 25 (no relay, no outside SMTP service).
    /// STARTTLS is used whenever the other server offers it.
    /// </summary>
    public sealed class RemoteDeliveryAgent : IRemoteDeliveryAgent
    {
        private readonly IMxResolver _mx;
        private readonly DeliveryOptions _options;
        private readonly SmtpOptions _smtp;
        private readonly ILogger<RemoteDeliveryAgent> _logger;

        public RemoteDeliveryAgent(IMxResolver mx, IOptions<DeliveryOptions> options, IOptions<SmtpOptions> smtp, ILogger<RemoteDeliveryAgent> logger)
        {
            _mx = mx;
            _options = options.Value;
            _smtp = smtp.Value;
            _logger = logger;
        }

        public async Task<IReadOnlyList<RecipientDeliveryResult>> DeliverAsync(
            string domain, string mailFrom, IReadOnlyList<string> recipients, byte[] rawMessage, CancellationToken ct)
        {
            IReadOnlyList<DeliveryTarget> targets;
            try
            {
                targets = await _mx.ResolveAsync(domain, ct);
            }
            catch (MxLookupException ex)
            {
                var state = ex.Permanent ? RecipientDeliveryState.PermanentFailure : RecipientDeliveryState.TemporaryFailure;
                return recipients.Select(r => new RecipientDeliveryResult(r, state, ex.Message)).ToList();
            }

            MimeMessage message;
            using (var ms = new MemoryStream(rawMessage, writable: false))
            {
                message = await MimeMessage.LoadAsync(ms, ct);
            }

            var lastError = "Could not connect to any mail server for " + domain;
            foreach (var target in targets)
            {
                using var client = new SmtpClient
                {
                    LocalDomain = _smtp.EffectiveHostName,
                    Timeout = Math.Max(5, _options.ConnectTimeoutSeconds) * 1000,
                    // Opportunistic TLS between mail servers: encrypt when possible, as other MTAs do.
                    ServerCertificateValidationCallback = (_, _, _, _) => true,
                    CheckCertificateRevocation = false
                };

                try
                {
                    using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    connectTimeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _options.ConnectTimeoutSeconds)));

                    var socket = new Socket(target.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(target.Address, _options.RemotePort), connectTimeout.Token);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }

                    await client.ConnectAsync(socket, target.Host, _options.RemotePort, SecureSocketOptions.StartTlsWhenAvailable, ct);
                }
                catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or SmtpProtocolException or SslHandshakeException or SmtpCommandException)
                {
                    if (ct.IsCancellationRequested) throw;
                    lastError = $"{target.Host} [{target.Address}]: {ex.Message}";
                    _logger.LogInformation("Could not connect to {Host} for {Domain}: {Error}", target.Host, domain, ex.Message);
                    continue;
                }

                var request = new RecordingSendRequest(
                    message,
                    new MailboxAddress(string.Empty, mailFrom),
                    recipients.Select(r => new MailboxAddress(string.Empty, r)).ToList());
                try
                {
                    await client.SendAsync(FormatOptions.Default, request, ct);
                    await client.DisconnectAsync(true, ct);

                    return recipients.Select(r =>
                        request.Rejected.TryGetValue(r, out var rejection)
                            ? new RecipientDeliveryResult(r, Classify(rejection.StatusCode), $"{target.Host} said: {(int)rejection.StatusCode} {rejection.ResponseText}")
                            : new RecipientDeliveryResult(r, RecipientDeliveryState.Delivered, $"{target.Host} accepted the message"))
                        .ToList();
                }
                catch (SmtpCommandException ex)
                {
                    var state = Classify(ex.StatusCode);
                    var detail = $"{target.Host} said: {(int)ex.StatusCode} {ex.Message}";
                    try { await client.DisconnectAsync(true, ct); } catch (Exception) { /* connection already unusable */ }

                    // Recipients the server refused one by one keep their own reason.
                    return recipients.Select(r =>
                        request.Rejected.TryGetValue(r, out var rejection)
                            ? new RecipientDeliveryResult(r, Classify(rejection.StatusCode), $"{target.Host} said: {(int)rejection.StatusCode} {rejection.ResponseText}")
                            : new RecipientDeliveryResult(r, state, detail))
                        .ToList();
                }
                catch (Exception ex) when (ex is SocketException or IOException or SmtpProtocolException or ServiceNotConnectedException
                    || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    // Lost the connection part way: try the next server; if none work, retry later.
                    lastError = $"{target.Host} [{target.Address}]: {ex.Message}";
                }
            }

            return recipients.Select(r => new RecipientDeliveryResult(r, RecipientDeliveryState.TemporaryFailure, lastError)).ToList();
        }

        private static RecipientDeliveryState Classify(SmtpStatusCode code)
        {
            return (int)code >= 500 ? RecipientDeliveryState.PermanentFailure : RecipientDeliveryState.TemporaryFailure;
        }

        /// <summary>Keeps a per-recipient record of RCPT refusals instead of failing the whole message on the first one.</summary>
        private sealed class RecordingSendRequest : SmtpSendRequest
        {
            public RecordingSendRequest(MimeMessage message, MailboxAddress sender, IEnumerable<MailboxAddress> recipients)
                : base(message, sender, recipients)
            {
            }

            public Dictionary<string, SmtpResponse> Rejected { get; } = new(StringComparer.OrdinalIgnoreCase);

            public override void OnRecipientNotAccepted(MailboxAddress recipient, SmtpResponse response)
            {
                Rejected[recipient.Address] = response;
            }
        }
    }
}
