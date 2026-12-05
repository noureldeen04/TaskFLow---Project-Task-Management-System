using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class SmtpAccountEmailSender(
    IOptions<SmtpEmailOptions> options,
    ILogger<SmtpAccountEmailSender> logger) : IAccountEmailSender
{
    private readonly SmtpEmailOptions _options = options.Value;

    public async Task SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        try
        {
            ValidateConfiguration();
        }
        catch (InvalidOperationException exception)
        {
            logger.LogError("SMTP configuration is invalid: {ConfigurationError}", exception.Message);
            throw;
        }

        MailAddress fromAddress;
        MailAddress recipientAddress;
        try
        {
            fromAddress = new MailAddress(_options.FromAddress, _options.FromDisplayName, Encoding.UTF8);
            recipientAddress = new MailAddress(recipient);
        }
        catch (FormatException)
        {
            logger.LogError("SMTP sender or recipient address failed email-address validation.");
            throw new InvalidOperationException("Configure valid Smtp:FromAddress and provide a valid recipient address.");
        }

        using var message = new MailMessage
        {
            From = fromAddress,
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8
        };
        message.To.Add(recipientAddress);
        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            UseDefaultCredentials = false,
            Timeout = 20000
        };
        if (!string.IsNullOrWhiteSpace(_options.Username))
            client.Credentials = new NetworkCredential(_options.Username, _options.Password);

#pragma warning disable SYSLIB0014
        try
        {
            logger.LogInformation("Sending an account email through the configured SMTP server.");
            await client.SendMailAsync(message, cancellationToken);
            logger.LogInformation("The configured SMTP server accepted an account email message.");
        }
        catch (SmtpException exception)
        {
            logger.LogError(
                "SMTP did not accept an account email message via {SmtpHost}:{SmtpPort} (TLS={TlsEnabled}). Status: {SmtpStatus}; failure type: {FailureType}.",
                _options.Host,
                _options.Port,
                _options.EnableSsl,
                exception.StatusCode,
                exception.GetType().Name);
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                "SMTP account email failed via {SmtpHost}:{SmtpPort} (TLS={TlsEnabled}); failure type: {FailureType}.",
                _options.Host,
                _options.Port,
                _options.EnableSsl,
                exception.GetType().Name);
            throw;
        }
#pragma warning restore SYSLIB0014
    }

    private void ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_options.Host))
            throw new InvalidOperationException("Configure Smtp:Host before sending account email.");
        if (_options.Port is < 1 or > 65535)
            throw new InvalidOperationException("Configure Smtp:Port as a valid TCP port.");
        if (!_options.EnableSsl)
            throw new InvalidOperationException("Account email requires TLS. Configure Smtp:EnableSsl=true and use a provider endpoint that supports STARTTLS.");
        if (string.IsNullOrWhiteSpace(_options.FromAddress))
            throw new InvalidOperationException("Configure Smtp:FromAddress with an address authorized by the SMTP provider.");

        var hasUsername = !string.IsNullOrWhiteSpace(_options.Username);
        var hasPassword = !string.IsNullOrEmpty(_options.Password);
        if (hasUsername != hasPassword)
            throw new InvalidOperationException("Configure both Smtp:Username and Smtp:Password, or leave both unset for an unauthenticated relay.");
    }
}
