using Microsoft.Extensions.Hosting;

namespace GPTMailServer.Services.SMTPServer
{
    public class SmtpServerBackgroundService : BackgroundService
    {
        private readonly LocalSmtpServer _smtpServer;

        public SmtpServerBackgroundService(LocalSmtpServer smtpServer)
        {
            _smtpServer = smtpServer;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await _smtpServer.StartAsync(stoppingToken);
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            _smtpServer.Stop();
            return base.StopAsync(cancellationToken);
        }
    }
}