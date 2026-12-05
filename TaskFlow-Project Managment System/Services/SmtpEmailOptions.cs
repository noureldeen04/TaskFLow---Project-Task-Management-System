using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string FromAddress { get; set; } = string.Empty;
    public string FromDisplayName { get; set; } = "TaskFlow";
    public string? Username { get; set; }
    public string? Password { get; set; }

    public IReadOnlyList<string> Validate()
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(Host) || Host.Any(char.IsWhiteSpace) || Uri.CheckHostName(Host) == UriHostNameType.Unknown)
            failures.Add("Smtp:Host must be a valid SMTP hostname or IP address.");
        if (Port is < 1 or > 65535)
            failures.Add("Smtp:Port must be a valid TCP port.");
        if (!EnableSsl)
            failures.Add("Smtp:EnableSsl must be true; account email requires TLS.");
        if (string.IsNullOrWhiteSpace(FromAddress) || !IsValidSender(FromAddress, FromDisplayName))
            failures.Add("Smtp:FromAddress must be a valid sender address authorized by the SMTP provider.");
        if (string.IsNullOrWhiteSpace(FromDisplayName))
            failures.Add("Smtp:FromDisplayName must not be empty.");

        var hasUsername = !string.IsNullOrWhiteSpace(Username);
        var hasPassword = !string.IsNullOrEmpty(Password);
        if (hasUsername != hasPassword)
            failures.Add("Configure both Smtp:Username and Smtp:Password, or leave both unset for an unauthenticated relay.");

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

public sealed class SmtpEmailOptionsValidator : IValidateOptions<SmtpEmailOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpEmailOptions options)
    {
        var failures = options.Validate();
        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}
