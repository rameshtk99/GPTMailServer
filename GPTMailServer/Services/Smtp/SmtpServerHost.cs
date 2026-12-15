using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using GPTMailServer.Options;
using Microsoft.Extensions.Options;

namespace GPTMailServer.Services.Smtp
{
    /// <summary>
    /// The built-in inbound SMTP server. It listens on SMTP:ListenAddress / SMTP:InboundPort (25 by default)
    /// and stores mail for local users. No Windows SMTP service or outside mail service is involved.
    /// </summary>
    public sealed class SmtpServerHost : BackgroundService
    {
        private readonly SmtpOptions _options;
        private readonly IInboundMailHandler _handler;
        private readonly ISpfValidator _spf;
        private readonly ILogger<SmtpServerHost> _logger;
        private readonly ILoggerFactory _loggerFactory;
        private readonly SemaphoreSlim _sessions;
        private readonly TaskCompletionSource<int> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private X509Certificate2? _certificate;

        public SmtpServerHost(
            IOptions<SmtpOptions> options,
            IInboundMailHandler handler,
            ISpfValidator spf,
            ILoggerFactory loggerFactory)
        {
            _options = options.Value;
            _handler = handler;
            _spf = spf;
            _loggerFactory = loggerFactory;
            _logger = loggerFactory.CreateLogger<SmtpServerHost>();
            _sessions = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentSessions));
        }

        /// <summary>Completes with the port actually bound (useful when InboundPort is 0), or 0 if the listener could not start.</summary>
        public Task<int> Started => _started.Task;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.InboundEnabled)
            {
                _logger.LogInformation("Built-in SMTP receiving is turned off (SMTP:InboundEnabled = false).");
                _started.TrySetResult(0);
                return;
            }

            _certificate = LoadCertificate();

            var address = IPAddress.TryParse(_options.ListenAddress, out var parsed) ? parsed : IPAddress.Any;
            var listener = new TcpListener(address, _options.InboundPort);
            try
            {
                listener.Start(512);
            }
            catch (SocketException ex)
            {
                // The web app keeps running; only receiving is unavailable.
                _logger.LogError(ex, "Built-in SMTP server could not listen on {Address}:{Port}. Is another mail service (for example the Windows SMTP service) using the port?",
                    address, _options.InboundPort);
                _started.TrySetResult(0);
                return;
            }

            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _logger.LogInformation("Built-in SMTP server listening on {Address}:{Port} for {Domain}", address, port, _options.Domain);
            _started.TrySetResult(port);

            using var registration = stoppingToken.Register(listener.Stop);
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await listener.AcceptTcpClientAsync(stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (SocketException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }

                    _ = Task.Run(() => HandleClientAsync(client, stoppingToken), CancellationToken.None);
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken stoppingToken)
        {
            using (client)
            {
                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
                if (!await _sessions.WaitAsync(0, stoppingToken))
                {
                    try
                    {
                        var stream = client.GetStream();
                        await stream.WriteAsync("421 4.3.2 Too many connections, try again later\r\n"u8.ToArray(), stoppingToken);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
                    {
                    }

                    return;
                }

                try
                {
                    client.NoDelay = true;
                    var session = new SmtpSession(
                        client.GetStream(),
                        remote,
                        _options,
                        _handler,
                        _options.SpfPolicy == SpfPolicy.Off ? null : _spf,
                        _certificate,
                        _loggerFactory.CreateLogger<SmtpSession>());
                    await session.RunAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
                {
                    _logger.LogDebug("SMTP connection from {Client} ended: {Error}", remote, ex.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "SMTP session from {Client} failed", remote);
                }
                finally
                {
                    _sessions.Release();
                }
            }
        }

        private X509Certificate2? LoadCertificate()
        {
            if (string.IsNullOrWhiteSpace(_options.CertificatePath))
            {
                return null;
            }

            try
            {
                return X509CertificateLoader.LoadPkcs12FromFile(_options.CertificatePath, _options.CertificatePassword);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not load the STARTTLS certificate; receiving continues without STARTTLS.");
                return null;
            }
        }

        public override void Dispose()
        {
            _certificate?.Dispose();
            _sessions.Dispose();
            base.Dispose();
        }
    }
}
