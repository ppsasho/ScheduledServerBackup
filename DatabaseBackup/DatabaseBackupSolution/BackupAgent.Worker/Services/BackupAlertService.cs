using MailKit;
using MailKit.Security;
using MimeKit;

namespace BackupAgent.Worker.Services
{
    public interface IBackupAlertService
    {
        Task SendNotificationAsync(
            string subject,
            string messageBody,
            CancellationToken cancellationToken = default);
    }

    public class BackupAlertService : IBackupAlertService
    {
        private readonly IConfiguration _config;
        private readonly ILogger<BackupAlertService> _logger;

        public BackupAlertService(IConfiguration config, ILogger<BackupAlertService> logger)
        {
            _config = config;
            _logger = logger;
        }

        public async Task SendNotificationAsync(
            string subject,
            string messageBody,
            CancellationToken cancellationToken = default)
        {
            var host = _config["EmailSettings:Host"] ?? _config["EmailHost"];
            var portRaw = _config["EmailSettings:Port"] ?? _config["EmailPort"];
            var username = _config["EmailSettings:Username"] ?? _config["EmailUsername"];
            var password = _config["EmailSettings:Password"] ?? _config["EmailPassword"];
            var toAddress = _config["EmailSettings:To"] ?? username;

            if (string.IsNullOrWhiteSpace(host) ||
                !int.TryParse(portRaw, out int port) ||
                string.IsNullOrWhiteSpace(username) ||
                string.IsNullOrWhiteSpace(toAddress))
            {
                _logger.LogWarning("Skipping email notification because email settings are incomplete.");
                return;
            }

            var email = new MimeMessage();
            email.From.Add(MailboxAddress.Parse(username));
            email.To.Add(MailboxAddress.Parse(toAddress));
            email.Subject = subject;
            email.Body = new TextPart(MimeKit.Text.TextFormat.Plain) { Text = messageBody };

            using var smtp = new MailKit.Net.Smtp.SmtpClient();

            var socketOptions = port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTlsWhenAvailable;

            await smtp.ConnectAsync(host, port, socketOptions, cancellationToken);

            if (!string.IsNullOrWhiteSpace(password))
            {
                await smtp.AuthenticateAsync(username, password, cancellationToken);
            }

            await smtp.SendAsync(email, cancellationToken);
            await smtp.DisconnectAsync(true, cancellationToken);
        }
    }
}