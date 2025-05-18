using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GPTMailServer.Models;
using GPTMailServer.Services.Receive;
using GPTMailServer.Services.Send;

namespace GPTMailServer.Services.SMTPServer
{
    public class LocalSmtpServer 
    {
        // comment added 
        private readonly int _port = 25; // Default SMTP port (must be open!)
        private TcpListener? _listener;
        private readonly ReceiveMailValidation _rvalid;
        private readonly IConfiguration _config;
        private readonly LogWriter _log;
        private readonly MailDataValidation _auth;

        public LocalSmtpServer(ReceiveMailValidation rvalid, IConfiguration config, LogWriter log, MailDataValidation auth)
        {
            _rvalid = rvalid;
            _config = config;
            _log = log;
            _auth = auth;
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

                    //isAuthorized = true; // just for deubg 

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
                    if (from == null)
                    {
                        await writer.WriteLineAsync("550 Sender address is required before sending data");
                        continue;
                    }

                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");

                    string? dataLine;
                    dataBuilder.Clear();

                    while ((dataLine = await reader.ReadLineAsync()) != null)
                    {
                        if (dataLine == ".") break;
                        dataBuilder.AppendLine(dataLine);
                    }

                    var emailContent = dataBuilder.ToString();
                    
                    Console.WriteLine("✉️  Received Email:");
                    Console.WriteLine($"FROM: {from}");
                    Console.WriteLine($"TO: {string.Join(", ", recipients)}");
                    Console.WriteLine("BODY:");
                    Console.WriteLine(dataBuilder.ToString());
                    _log.WriteLog($"EmailContent /n .{emailContent}");
                    _log.WriteLog($"From: /n {from}");
                    _log.WriteLog($"Recipients: /n {recipients}");

                    // Here you can save the email to a database or process it further
                    foreach (var recipient in recipients)
                    {
                        var preparedData = new EmailStorageRequest()
                        {
                            EmailData = emailContent,
                            From = from,
                            Recipients = recipient
                        };

                        // logger added to capture the email content

                        

                        bool saveResult = await SaveEmailToApi(preparedData);

                        if (saveResult)
                        {
                            await writer.WriteLineAsync("250 Message received and stored");
                        }
                        else
                        {
                            await writer.WriteLineAsync("451 Message received but storage failed");
                        }
                    }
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

        private async Task<bool> SaveEmailToApi(EmailStorageRequest emailData)
        {
            //var remoteEndPoint = emailData.RemoteEndPoint as IPEndPoint;
            //var clientIP = remoteEndPoint?.Address.ToString();

            var configDetails = _config.GetSection("SMTP");
            var localurl = configDetails["LocalUrl"];
            if (string.IsNullOrEmpty(localurl))
            {
                Console.WriteLine("Local URL is not configured.");
                return false;
            }

            try
            {
                using var httpClient = new HttpClient();

                var json = JsonSerializer.Serialize(emailData);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var apiUrl = $"{localurl.TrimEnd('/')}/API/mail/inbox";
                
                var response = await httpClient.PostAsync(apiUrl, content);
                if(!response.IsSuccessStatusCode)
                {
                    //Console.WriteLine($"Error saving email to API: {response.StatusCode}");
                    _log.WriteLog($"Error saving email to API: {response.StatusCode}");
                }
                else
                {
                    //Console.WriteLine("Email saved successfully.");
                    _log.WriteLog("Email saved successfully.");
                }

                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                //Console.WriteLine($"Error saving email to API: {ex.Message}");
                _log.WriteLog($"Error saving email to API: {ex.Message}");
                return false;
            }
        }
    }
}
