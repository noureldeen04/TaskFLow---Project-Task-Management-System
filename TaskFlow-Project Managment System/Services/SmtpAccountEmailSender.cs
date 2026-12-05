using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class SmtpAccountEmailSender(IOptions<SmtpEmailOptions> options) : IAccountEmailSender
{
    private readonly SmtpEmailOptions _options = options.Value;

    public async Task SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Host) || string.IsNullOrWhiteSpace(_options.FromAddress))
            throw new InvalidOperationException("Configure Smtp:Host and Smtp:FromAddress before sending account email.");

        using var message = new MailMessage(_options.FromAddress, recipient, subject, htmlBody) { IsBodyHtml = true };
        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            Credentials = string.IsNullOrWhiteSpace(_options.Username)
                ? CredentialCache.DefaultNetworkCredentials
                : new NetworkCredential(_options.Username, _options.Password)
        };
#pragma warning disable SYSLIB0014
        await client.SendMailAsync(message, cancellationToken);
#pragma warning restore SYSLIB0014
    }
}
