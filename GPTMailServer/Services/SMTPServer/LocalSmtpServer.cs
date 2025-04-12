using System.Net;
using System.Net.Sockets;
using System.Text;
using GPTMailServer.Services.Receive;

namespace GPTMailServer.Services.SMTPServer
{
    public class LocalSmtpServer 
    {
        // comment added 
        private readonly int _port = 25; // Default SMTP port (must be open!)
        private TcpListener? _listener;
        private readonly ReceiveMailValidation _rvalid;

        public LocalSmtpServer(ReceiveMailValidation rvalid)
        {
            _rvalid = rvalid;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();

            Console.WriteLine($"✅ SMTP Server started and listening on port {_port}...");

            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync();

                _ = Task.Run(async () =>
                {
                    Console.WriteLine("📥 Incoming connection...");
                    await HandleClientAsync(client);
                });
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII);
            var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true };

            // 1. Send initial SMTP banner
            await writer.WriteLineAsync("220 gptmailserver.local ESMTP Service Ready");

            string? from = null;
            List<string> recipients = new();
            StringBuilder dataBuilder = new(); 

            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line == null) break;

                Console.WriteLine($"📨 {line}");

                if (line.StartsWith("HELO") || line.StartsWith("EHLO"))
                {
                    await writer.WriteLineAsync("250 Hello");
                }
                else if (line.StartsWith("MAIL FROM:"))
                {
                    from = line.Substring(10).Trim('<', '>', ' ');
                    var domain = from.Split('@').Last();
                    //bool isAuthorized = await _rvalid.ValidateSPF(domain, client.Client.RemoteEndPoint.ToString());
                    var remoteEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
                    var clientIP = remoteEndPoint?.Address.ToString();

                    if (clientIP == null)
                    {
                        await writer.WriteLineAsync("500 Command not recognized");
                        continue;
                    }

                    bool isAuthorized = await _rvalid.ValidateSPF(domain, clientIP);

                    if (isAuthorized)
                        await writer.WriteLineAsync("250 OK");
                    else
                        await writer.WriteLineAsync("550 SPF validation failed");

                }
                else if (line.StartsWith("RCPT TO:"))
                {
                    var recipient = line.Substring(8).Trim('<', '>', ' ');
                    recipients.Add(recipient);
                    await writer.WriteLineAsync("250 OK");
                }
                else if (line.StartsWith("DATA"))
                {
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");

                    string? dataLine;
                    dataBuilder.Clear();

                    while ((dataLine = await reader.ReadLineAsync()) != null)
                    {
                        if (dataLine == ".") break;
                        dataBuilder.AppendLine(dataLine);
                    }

                    Console.WriteLine("✉️  Received Email:");
                    Console.WriteLine($"FROM: {from}");
                    Console.WriteLine($"TO: {string.Join(", ", recipients)}");
                    Console.WriteLine("BODY:");
                    Console.WriteLine(dataBuilder.ToString());

                    await writer.WriteLineAsync("250 Message received");
                }
                else if (line.StartsWith("QUIT"))
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync("500 Command not recognized");
                }
            }

            client.Close();
            Console.WriteLine("❌ Client disconnected");
        }

        public void Stop()
        {
            _listener?.Stop();
        }
    }
}
