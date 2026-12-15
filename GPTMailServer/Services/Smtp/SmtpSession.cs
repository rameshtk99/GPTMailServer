using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using GPTMailServer.Options;

namespace GPTMailServer.Services.Smtp
{
    /// <summary>
    /// One inbound SMTP conversation (RFC 5321) on the built-in server. It accepts mail for local
    /// mailboxes only: relaying to other domains is refused and there is no AUTH, because users send
    /// through the web app or the API, never through this port.
    /// </summary>
    public sealed class SmtpSession
    {
        private const int MaxCommandLineLength = 4096;
        private const int MaxBadCommands = 10;

        private readonly Stream _baseStream;
        private readonly IPAddress _clientAddress;
        private readonly SmtpOptions _options;
        private readonly IInboundMailHandler _handler;
        private readonly ISpfValidator? _spf;
        private readonly X509Certificate2? _certificate;
        private readonly ILogger _logger;

        private Stream _stream;
        private LineReader _reader;
        private SmtpEnvelope? _envelope;
        private string _heloName = string.Empty;
        private bool _extended;
        private bool _secure;
        private int _badCommands;

        public SmtpSession(
            Stream stream,
            IPAddress clientAddress,
            SmtpOptions options,
            IInboundMailHandler handler,
            ISpfValidator? spf,
            X509Certificate2? certificate,
            ILogger logger)
        {
            _baseStream = stream;
            _stream = stream;
            _clientAddress = clientAddress.IsIPv4MappedToIPv6 ? clientAddress.MapToIPv4() : clientAddress;
            _options = options;
            _handler = handler;
            _spf = spf;
            _certificate = certificate;
            _logger = logger;
            _reader = new LineReader(stream);
        }

        private string HostName => _options.EffectiveHostName;

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            await ReplyAsync($"220 {HostName} ESMTP ready", cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await ReadLineAsync(MaxCommandLineLength, cancellationToken);
                if (read == null)
                {
                    return;
                }

                var line = read.Value.Data;
                if (read.Value.TooLong)
                {
                    await ReplyAsync("500 5.5.2 Line too long", cancellationToken);
                    if (await CountBadCommandAsync(cancellationToken)) return;
                    continue;
                }

                var text = Encoding.ASCII.GetString(line);
                var space = text.IndexOf(' ');
                var verb = (space < 0 ? text : text[..space]).ToUpperInvariant();
                var argument = space < 0 ? string.Empty : text[(space + 1)..].Trim();

                switch (verb)
                {
                    case "EHLO":
                        await HandleHeloAsync(argument, extended: true, cancellationToken);
                        break;
                    case "HELO":
                        await HandleHeloAsync(argument, extended: false, cancellationToken);
                        break;
                    case "MAIL":
                        await HandleMailAsync(argument, cancellationToken);
                        break;
                    case "RCPT":
                        await HandleRcptAsync(argument, cancellationToken);
                        break;
                    case "DATA":
                        await HandleDataAsync(cancellationToken);
                        break;
                    case "RSET":
                        _envelope = null;
                        await ReplyAsync("250 2.0.0 OK", cancellationToken);
                        break;
                    case "NOOP":
                        await ReplyAsync("250 2.0.0 OK", cancellationToken);
                        break;
                    case "VRFY":
                        await ReplyAsync("252 2.5.0 Cannot verify user, but will accept message", cancellationToken);
                        break;
                    case "HELP":
                        await ReplyAsync("214 2.0.0 See RFC 5321", cancellationToken);
                        break;
                    case "STARTTLS":
                        if (!await HandleStartTlsAsync(argument, cancellationToken)) return;
                        break;
                    case "QUIT":
                        await ReplyAsync($"221 2.0.0 {HostName} closing connection", cancellationToken);
                        return;
                    case "AUTH":
                        await ReplyAsync("502 5.5.1 AUTH not available on this port", cancellationToken);
                        break;
                    default:
                        await ReplyAsync("500 5.5.1 Command not recognized", cancellationToken);
                        if (await CountBadCommandAsync(cancellationToken)) return;
                        break;
                }
            }
        }

        private async Task<bool> CountBadCommandAsync(CancellationToken ct)
        {
            if (++_badCommands < MaxBadCommands)
            {
                return false;
            }

            await ReplyAsync("421 4.7.0 Too many errors, closing connection", ct);
            return true;
        }

        private async Task HandleHeloAsync(string argument, bool extended, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                await ReplyAsync("501 5.5.4 Domain name required", ct);
                return;
            }

            _heloName = argument.Split(' ')[0];
            _extended = extended;
            _envelope = null;

            if (!extended)
            {
                await ReplyAsync($"250 {HostName}", ct);
                return;
            }

            var lines = new List<string>
            {
                $"{HostName} greets {_heloName}",
                "PIPELINING",
                $"SIZE {_options.MaxMessageSizeBytes.ToString(CultureInfo.InvariantCulture)}",
                "8BITMIME",
                "ENHANCEDSTATUSCODES"
            };
            if (_certificate != null && !_secure)
            {
                lines.Add("STARTTLS");
            }

            await ReplyMultiAsync(250, lines, ct);
        }

        private async Task<bool> HandleStartTlsAsync(string argument, CancellationToken ct)
        {
            if (_certificate == null || _secure)
            {
                await ReplyAsync("502 5.5.1 STARTTLS not available", ct);
                return true;
            }

            if (!string.IsNullOrEmpty(argument))
            {
                await ReplyAsync("501 5.5.4 No parameters allowed", ct);
                return true;
            }

            await ReplyAsync("220 2.0.0 Ready to start TLS", ct);
            var ssl = new SslStream(_baseStream, leaveInnerStreamOpen: false);
            try
            {
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false
                }, ct);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
                _logger.LogInformation("STARTTLS handshake with {Client} failed: {Error}", _clientAddress, ex.Message);
                return false;
            }

            _stream = ssl;
            _reader = new LineReader(ssl);
            _secure = true;
            // RFC 3207: the session starts over after TLS.
            _heloName = string.Empty;
            _envelope = null;
            return true;
        }

        private async Task HandleMailAsync(string argument, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_heloName))
            {
                await ReplyAsync("503 5.5.1 Send EHLO or HELO first", ct);
                return;
            }

            if (_envelope != null)
            {
                await ReplyAsync("503 5.5.1 Sender already given", ct);
                return;
            }

            if (!TryParsePath(argument, "FROM:", out var address, out var parameters))
            {
                await ReplyAsync("501 5.5.4 Syntax: MAIL FROM:<address>", ct);
                return;
            }

            if (address.Length > 0 && !IsValidMailbox(address))
            {
                await ReplyAsync("553 5.1.7 Sender address is not valid", ct);
                return;
            }

            if (parameters.TryGetValue("SIZE", out var sizeText)
                && long.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
                && size > _options.MaxMessageSizeBytes)
            {
                await ReplyAsync("552 5.3.4 Message size exceeds fixed limit", ct);
                return;
            }

            var envelope = new SmtpEnvelope
            {
                ClientAddress = _clientAddress,
                HeloName = _heloName,
                MailFrom = address,
                Secure = _secure
            };

            if (_spf != null && _options.SpfPolicy != SpfPolicy.Off)
            {
                var domain = address.Length > 0 ? address[(address.LastIndexOf('@') + 1)..] : _heloName;
                try
                {
                    envelope.Spf = await _spf.CheckAsync(_clientAddress, domain, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "SPF check failed for {Domain}", domain);
                    envelope.Spf = SpfResult.TempError;
                }

                if (_options.SpfPolicy == SpfPolicy.Reject && envelope.Spf == SpfResult.Fail)
                {
                    await ReplyAsync("550 5.7.23 SPF check failed: this host may not send mail for that domain", ct);
                    return;
                }
            }

            _envelope = envelope;
            await ReplyAsync("250 2.1.0 Sender OK", ct);
        }

        private async Task HandleRcptAsync(string argument, CancellationToken ct)
        {
            if (_envelope == null)
            {
                await ReplyAsync("503 5.5.1 Send MAIL first", ct);
                return;
            }

            if (!TryParsePath(argument, "TO:", out var address, out _) || !IsValidMailbox(address))
            {
                await ReplyAsync("501 5.1.3 Syntax: RCPT TO:<address>", ct);
                return;
            }

            if (_envelope.Recipients.Count >= _options.MaxRecipientsPerMessage)
            {
                await ReplyAsync("452 4.5.3 Too many recipients", ct);
                return;
            }

            RecipientCheck check;
            try
            {
                check = await _handler.CheckRecipientAsync(address, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Recipient lookup failed");
                check = RecipientCheck.TemporaryFailure;
            }

            switch (check)
            {
                case RecipientCheck.Accept:
                    if (!_envelope.Recipients.Contains(address, StringComparer.OrdinalIgnoreCase))
                    {
                        _envelope.Recipients.Add(address);
                    }

                    await ReplyAsync("250 2.1.5 Recipient OK", ct);
                    break;
                case RecipientCheck.NotLocalDomain:
                    await ReplyAsync("554 5.7.1 Relay access denied", ct);
                    break;
                case RecipientCheck.UnknownUser:
                    await ReplyAsync("550 5.1.1 No such user here", ct);
                    break;
                default:
                    await ReplyAsync("451 4.3.0 Temporary failure, try again later", ct);
                    break;
            }
        }

        private async Task HandleDataAsync(CancellationToken ct)
        {
            if (_envelope == null)
            {
                await ReplyAsync("503 5.5.1 Send MAIL first", ct);
                return;
            }

            if (_envelope.Recipients.Count == 0)
            {
                await ReplyAsync("554 5.5.1 No valid recipients", ct);
                return;
            }

            await ReplyAsync("354 Start mail input; end with <CRLF>.<CRLF>", ct);

            var envelope = _envelope;
            _envelope = null;

            using var body = new MemoryStream();
            var tooBig = false;
            while (true)
            {
                var read = await ReadLineAsync(_options.MaxMessageSizeBytes, ct);
                if (read == null)
                {
                    return; // connection closed in the middle of DATA: nothing is stored
                }

                var line = read.Value.Data;
                if (!read.Value.TooLong && line.Length == 1 && line[0] == (byte)'.')
                {
                    break;
                }

                var offset = line.Length > 0 && line[0] == (byte)'.' ? 1 : 0; // dot-unstuffing
                if (tooBig || read.Value.TooLong || body.Length + line.Length + 2 > _options.MaxMessageSizeBytes)
                {
                    tooBig = true;
                    continue;
                }

                body.Write(line, offset, line.Length - offset);
                body.Write("\r\n"u8);
            }

            if (tooBig)
            {
                await ReplyAsync("552 5.3.4 Message size exceeds fixed limit", ct);
                return;
            }

            var raw = BuildTraceHeaders(envelope).Concat(body.ToArray()).ToArray();

            DeliveryOutcome outcome;
            try
            {
                outcome = await _handler.DeliverAsync(envelope, raw, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Storing an incoming message failed");
                outcome = DeliveryOutcome.TemporaryFailure;
            }

            switch (outcome)
            {
                case DeliveryOutcome.Accepted:
                    await ReplyAsync("250 2.0.0 Message accepted for delivery", ct);
                    break;
                case DeliveryOutcome.Rejected:
                    await ReplyAsync("554 5.6.0 Message rejected", ct);
                    break;
                default:
                    await ReplyAsync("451 4.3.0 Could not store message, try again later", ct);
                    break;
            }
        }

        private byte[] BuildTraceHeaders(SmtpEnvelope envelope)
        {
            var now = DateTimeOffset.UtcNow.ToString("ddd, dd MMM yyyy HH:mm:ss +0000", CultureInfo.InvariantCulture);
            var protocol = (_extended ? "ESMTP" : "SMTP") + (envelope.Secure ? "S" : string.Empty);
            var sb = new StringBuilder();

            if (_spf != null && _options.SpfPolicy != SpfPolicy.Off)
            {
                sb.Append("Received-SPF: ").Append(envelope.Spf.ToString().ToLowerInvariant())
                  .Append(" (").Append(HostName).Append(") client-ip=").Append(envelope.ClientAddress)
                  .Append("; envelope-from=\"").Append(Sanitize(envelope.MailFrom)).Append("\"; helo=")
                  .Append(Sanitize(envelope.HeloName)).Append(";\r\n");
            }

            sb.Append("Received: from ").Append(Sanitize(envelope.HeloName))
              .Append(" ([").Append(envelope.ClientAddress).Append("])\r\n\tby ").Append(HostName)
              .Append(" with ").Append(protocol).Append(";\r\n\t").Append(now).Append("\r\n");

            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private static string Sanitize(string value)
        {
            var sb = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                if (c >= 33 && c <= 126 && c != '"' && c != ';' && c != '(' && c != ')')
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 255 ? sb.ToString(0, 255) : sb.ToString();
        }

        internal static bool TryParsePath(string argument, string prefix, out string address, out Dictionary<string, string> parameters)
        {
            address = string.Empty;
            parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (!argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var rest = argument[prefix.Length..].TrimStart();
            if (!rest.StartsWith('<'))
            {
                return false;
            }

            var close = rest.IndexOf('>');
            if (close < 0)
            {
                return false;
            }

            address = rest[1..close].Trim();
            // Source routes (<@a,@b:user@host>) are ignored as RFC 5321 allows.
            var colon = address.IndexOf(':');
            if (address.StartsWith('@') && colon > 0)
            {
                address = address[(colon + 1)..];
            }

            foreach (var part in rest[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq > 0)
                {
                    parameters[part[..eq]] = part[(eq + 1)..];
                }
                else
                {
                    parameters[part] = string.Empty;
                }
            }

            return true;
        }

        internal static bool IsValidMailbox(string address)
        {
            if (address.Length > 320)
            {
                return false;
            }

            var at = address.LastIndexOf('@');
            if (at <= 0 || at == address.Length - 1 || address.Length - at - 1 > 255 || at > 64)
            {
                return false;
            }

            foreach (var c in address)
            {
                if (c <= ' ' || c >= 127 || c == '<' || c == '>' || c == ',')
                {
                    return false;
                }
            }

            return true;
        }

        private async Task<LineResult?> ReadLineAsync(int maxLength, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.CommandTimeoutSeconds)));
            try
            {
                return await _reader.ReadLineAsync(maxLength, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await TryReplyAsync("421 4.4.2 Timeout, closing connection");
                return null;
            }
        }

        private async Task TryReplyAsync(string line)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await ReplyAsync(line, cts.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }

        private async Task ReplyAsync(string line, CancellationToken ct)
        {
            var bytes = Encoding.ASCII.GetBytes(line + "\r\n");
            await _stream.WriteAsync(bytes, ct);
            await _stream.FlushAsync(ct);
        }

        private async Task ReplyMultiAsync(int code, IReadOnlyList<string> lines, CancellationToken ct)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < lines.Count; i++)
            {
                sb.Append(code.ToString(CultureInfo.InvariantCulture))
                  .Append(i == lines.Count - 1 ? ' ' : '-')
                  .Append(lines[i]).Append("\r\n");
            }

            await _stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
            await _stream.FlushAsync(ct);
        }

        private readonly record struct LineResult(byte[] Data, bool TooLong);

        /// <summary>Reads CRLF-terminated lines as raw bytes, so 8-bit message content passes through unchanged.</summary>
        private sealed class LineReader
        {
            private readonly Stream _stream;
            private readonly byte[] _buffer = new byte[8192];
            private int _start;
            private int _end;

            public LineReader(Stream stream)
            {
                _stream = stream;
            }

            /// <summary>
            /// Returns the next line without its line ending, or null at end of stream. A line longer than
            /// maxLength is read to its end but not kept, and comes back marked TooLong.
            /// </summary>
            public async Task<LineResult?> ReadLineAsync(int maxLength, CancellationToken ct)
            {
                var line = new MemoryStream();
                var overflow = false;
                while (true)
                {
                    if (_start == _end)
                    {
                        _start = 0;
                        _end = await _stream.ReadAsync(_buffer.AsMemory(0, _buffer.Length), ct);
                        if (_end == 0)
                        {
                            return line.Length > 0 && !overflow ? new LineResult(line.ToArray(), false) : null;
                        }
                    }

                    var newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
                    var stop = newline < 0 ? _end : newline;
                    if (!overflow)
                    {
                        line.Write(_buffer, _start, stop - _start);
                        if (line.Length > maxLength + 1)
                        {
                            overflow = true;
                            line.SetLength(0);
                        }
                    }

                    if (newline < 0)
                    {
                        _start = _end;
                        continue;
                    }

                    _start = newline + 1;
                    if (overflow)
                    {
                        return new LineResult(Array.Empty<byte>(), true);
                    }

                    var result = line.ToArray();
                    if (result.Length > 0 && result[^1] == (byte)'\r')
                    {
                        Array.Resize(ref result, result.Length - 1);
                    }

                    return result.Length > maxLength ? new LineResult(Array.Empty<byte>(), true) : new LineResult(result, false);
                }
            }
        }
    }
}
