using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GPTMailServer.Options;
using GPTMailServer.Services.Delivery;
using GPTMailServer.Services.Smtp;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Xunit;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace GPTMailServer.Tests
{
    /// <summary>Records what the built-in server accepted instead of writing to a database.</summary>
    internal sealed class RecordingHandler : IInboundMailHandler
    {
        public HashSet<string> Users { get; } = new(StringComparer.OrdinalIgnoreCase) { "bikash@test.local", "asha@test.local" };
        public ConcurrentQueue<(SmtpEnvelope Envelope, byte[] Raw)> Delivered { get; } = new();

        public Task<RecipientCheck> CheckRecipientAsync(string address, CancellationToken cancellationToken)
        {
            if (!address.EndsWith("@test.local", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(RecipientCheck.NotLocalDomain);
            return Task.FromResult(Users.Contains(address) ? RecipientCheck.Accept : RecipientCheck.UnknownUser);
        }

        public Task<DeliveryOutcome> DeliverAsync(SmtpEnvelope envelope, byte[] rawMessage, CancellationToken cancellationToken)
        {
            Delivered.Enqueue((envelope, rawMessage));
            return Task.FromResult(DeliveryOutcome.Accepted);
        }
    }

    internal sealed class FixedSpf : ISpfValidator
    {
        public SpfResult Result { get; set; } = SpfResult.Pass;
        public Task<SpfResult> CheckAsync(IPAddress clientIp, string senderDomain, CancellationToken cancellationToken = default) => Task.FromResult(Result);
    }

    internal sealed class LoopbackMx : IMxResolver
    {
        public Task<IReadOnlyList<DeliveryTarget>> ResolveAsync(string domain, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<DeliveryTarget>>(new[] { new DeliveryTarget("localhost", IPAddress.Loopback) });
    }

    /// <summary>Starts the real built-in SMTP server on a free loopback port. Nothing leaves this machine.</summary>
    public sealed class SmtpServerFixture : IAsyncLifetime
    {
        internal RecordingHandler Handler { get; } = new();
        internal FixedSpf Spf { get; } = new();
        internal SmtpOptions Options { get; } = new()
        {
            Domain = "test.local",
            HostName = "mx.test.local",
            InboundEnabled = true,
            ListenAddress = "127.0.0.1",
            InboundPort = 0,
            MaxMessageSizeBytes = 64 * 1024,
            MaxRecipientsPerMessage = 5,
            MaxConcurrentSessions = 10,
            CommandTimeoutSeconds = 30,
            SpfPolicy = SpfPolicy.Tag
        };

        private SmtpServerHost? _host;
        public int Port { get; private set; }

        public async Task InitializeAsync()
        {
            _host = new SmtpServerHost(MsOptions.Create(Options), Handler, Spf, NullLoggerFactory.Instance);
            await _host.StartAsync(CancellationToken.None);
            Port = await _host.Started.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(Port > 0, "SMTP server did not start");
        }

        public async Task DisposeAsync()
        {
            if (_host != null)
            {
                await _host.StopAsync(CancellationToken.None);
                _host.Dispose();
            }
        }
    }

    public class SmtpServerTests : IClassFixture<SmtpServerFixture>
    {
        private readonly SmtpServerFixture _server;

        public SmtpServerTests(SmtpServerFixture server) => _server = server;

        private async Task<SmtpClient> ConnectAsync()
        {
            var client = new SmtpClient { Timeout = 15000, LocalDomain = "client.example.org" };
            await client.ConnectAsync("127.0.0.1", _server.Port, SecureSocketOptions.None);
            return client;
        }

        private static MimeMessage Message(string to, string subject, string body = "Hello")
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Ram", "ram@example.org"));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = subject;
            message.Body = new TextPart("plain") { Text = body };
            return message;
        }

        [Fact]
        public async Task AcceptsMailForALocalUserAndAddsTraceHeaders()
        {
            var subject = "Accept " + Guid.NewGuid();
            using (var client = await ConnectAsync())
            {
                await client.SendAsync(new SmtpSendRequest(Message("bikash@test.local", subject)));
                await client.DisconnectAsync(true);
            }

            var delivered = _server.Handler.Delivered.Single(d => Encoding.UTF8.GetString(d.Raw).Contains(subject));
            Assert.Equal(new[] { "bikash@test.local" }, delivered.Envelope.Recipients);
            Assert.Equal("ram@example.org", delivered.Envelope.MailFrom);
            var raw = Encoding.UTF8.GetString(delivered.Raw);
            Assert.StartsWith("Received-SPF: pass", raw, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Received: from", raw);
            Assert.Contains("by mx.test.local", raw);
        }

        [Fact]
        public async Task RefusesToRelayToOtherDomains()
        {
            using var client = await ConnectAsync();
            var ex = await Assert.ThrowsAsync<SmtpCommandException>(() => client.SendAsync(new SmtpSendRequest(Message("someone@gmail.com", "relay"))));
            Assert.True((int)ex.StatusCode >= 550, "relay must be refused permanently");
        }

        [Fact]
        public async Task RefusesUnknownLocalUsers()
        {
            using var client = await ConnectAsync();
            var ex = await Assert.ThrowsAsync<SmtpCommandException>(() => client.SendAsync(new SmtpSendRequest(Message("nobody@test.local", "unknown"))));
            Assert.Equal(SmtpErrorCode.RecipientNotAccepted, ex.ErrorCode);
            Assert.Equal(550, (int)ex.StatusCode);
        }

        [Fact]
        public async Task RefusesMessagesOverTheSizeLimit()
        {
            using var client = await ConnectAsync();
            var big = Message("bikash@test.local", "big", new string('x', 200 * 1024));
            var ex = await Assert.ThrowsAsync<SmtpCommandException>(() => client.SendAsync(new SmtpSendRequest(big)));
            Assert.Equal(552, (int)ex.StatusCode);
            Assert.DoesNotContain(_server.Handler.Delivered, d => Encoding.UTF8.GetString(d.Raw).Contains("Subject: big"));
        }

        [Fact]
        public async Task SpeaksPlainSmtpWithoutAClient()
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, _server.Port);
            using var stream = tcp.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

            Assert.StartsWith("220 ", await reader.ReadLineAsync());
            await writer.WriteLineAsync("DATA");
            Assert.StartsWith("503", await reader.ReadLineAsync());
            await writer.WriteLineAsync("BOGUS");
            Assert.StartsWith("500", await reader.ReadLineAsync());
            await writer.WriteLineAsync("MAIL FROM:<not an address>");
            var reply = await reader.ReadLineAsync();
            Assert.True(reply!.StartsWith("501") || reply.StartsWith("503"), reply);
            await writer.WriteLineAsync("QUIT");
            Assert.StartsWith("221", await reader.ReadLineAsync());
        }

        [Fact]
        public async Task OutboundAgentReportsEachRecipient()
        {
            var agent = CreateAgent(_server.Port);
            var raw = Encoding.UTF8.GetBytes("From: asha@sender.example\r\nTo: bikash@test.local\r\nSubject: outbound mixed\r\n\r\nHi\r\n");

            var results = await agent.DeliverAsync("test.local", "asha@sender.example", new[] { "bikash@test.local", "nobody@test.local" }, raw, CancellationToken.None);

            Assert.Equal(RecipientDeliveryState.Delivered, results.Single(r => r.Address == "bikash@test.local").State);
            Assert.Equal(RecipientDeliveryState.PermanentFailure, results.Single(r => r.Address == "nobody@test.local").State);
        }

        [Fact]
        public async Task OutboundAgentFailsPermanentlyWhenEveryRecipientIsRefused()
        {
            var agent = CreateAgent(_server.Port);
            var raw = Encoding.UTF8.GetBytes("From: asha@sender.example\r\nSubject: nobody\r\n\r\nHi\r\n");

            var results = await agent.DeliverAsync("test.local", "asha@sender.example", new[] { "nobody@test.local", "ghost@test.local" }, raw, CancellationToken.None);

            Assert.All(results, r => Assert.Equal(RecipientDeliveryState.PermanentFailure, r.State));
        }

        [Fact]
        public async Task OutboundAgentRetriesLaterWhenNoServerAnswers()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var closedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();

            var agent = CreateAgent(closedPort);
            var raw = Encoding.UTF8.GetBytes("Subject: x\r\n\r\nHi\r\n");
            var results = await agent.DeliverAsync("test.local", "a@sender.example", new[] { "bikash@test.local" }, raw, CancellationToken.None);

            Assert.Equal(RecipientDeliveryState.TemporaryFailure, Assert.Single(results).State);
        }

        private static RemoteDeliveryAgent CreateAgent(int port)
        {
            var delivery = new DeliveryOptions { RemotePort = port, ConnectTimeoutSeconds = 10, AllowPrivateTargets = true };
            var smtp = new SmtpOptions { Domain = "sender.example", HostName = "mx.sender.example" };
            return new RemoteDeliveryAgent(new LoopbackMx(), MsOptions.Create(delivery), MsOptions.Create(smtp), NullLogger<RemoteDeliveryAgent>.Instance);
        }
    }
}
