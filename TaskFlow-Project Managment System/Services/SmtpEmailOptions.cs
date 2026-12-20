using System.Net.Mail;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string SenderEmail { get; set; } = string.Empty;
    public string SenderName { get; set; } = "TaskFlow";
    public string? Username { get; set; }
    public string? Password { get; set; }

    public IReadOnlyList<string> Validate()
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(Host) || Host.Any(char.IsWhiteSpace) || Uri.CheckHostName(Host) == UriHostNameType.Unknown)
            failures.Add("SmtpSettings:Host must be a valid SMTP hostname or IP address.");
        if (Port is < 1 or > 65535)
            failures.Add("SmtpSettings:Port must be a valid TCP port.");
        if (!EnableSsl)
            failures.Add("SmtpSettings:EnableSsl must be true; account email requires TLS.");
        if (string.IsNullOrWhiteSpace(SenderEmail) || !IsValidSender(SenderEmail, SenderName))
            failures.Add("SmtpSettings:SenderEmail must be a valid sender address authorized by the SMTP provider.");
        if (string.IsNullOrWhiteSpace(SenderName))
            failures.Add("SmtpSettings:SenderName must not be empty.");

        var hasUsername = !string.IsNullOrWhiteSpace(Username);
        var hasPassword = !string.IsNullOrWhiteSpace(Password);
        if (!hasUsername || !hasPassword)
            failures.Add("Configure both SmtpSettings:Username and SmtpSettings:Password.");

        return failures;
    }

    private static bool IsValidSender(string address, string displayName)
    {
        try
        {
            _ = new MailAddress(address, displayName);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
