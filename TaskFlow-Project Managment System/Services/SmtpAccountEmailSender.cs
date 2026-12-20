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
            fromAddress = new MailAddress(_options.SenderEmail, _options.SenderName, Encoding.UTF8);
            recipientAddress = new MailAddress(recipient);
        }
        catch (FormatException)
        {
            logger.LogError("SMTP sender or recipient address failed email-address validation.");
            throw new InvalidOperationException("Configure valid SmtpSettings:SenderEmail and provide a valid recipient address.");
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
        client.Credentials = new NetworkCredential(_options.Username, _options.Password);

#pragma warning disable SYSLIB0014
        try
        {
            logger.LogInformation("Sending an account email through the configured SMTP server.");
            await client.SendMailAsync(message, cancellationToken);
            logger.LogInformation("The configured SMTP server accepted an account email message.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError("SMTP delivery failed. Failure type: {FailureType}. Status: {Status}.",
                exception.GetType().Name, (exception as SmtpException)?.StatusCode);
            throw new SmtpException("SMTP delivery failed. Check the SMTP settings and provider status.");
        }
#pragma warning restore SYSLIB0014
    }

    private void ValidateConfiguration()
    {
        var failures = _options.Validate();
        if (failures.Count > 0)
            throw new InvalidOperationException(string.Join(" ", failures));
    }
}
