using System.Text;
using Microsoft.Extensions.Options;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class OtpOptions
{
    /// <summary>
    /// Dedicated secret used to HMAC one-time verification codes. This must not be the
    /// SMTP password or any other credential used by another feature.
    /// </summary>
    public string HmacSecret { get; set; } = string.Empty;

    public int Length { get; set; } = 6;
    public int ExpiryMinutes { get; set; } = 5;
    public int ResendCooldownSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 5;

    public IReadOnlyList<string> Validate()
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(HmacSecret) || Encoding.UTF8.GetByteCount(HmacSecret) < 32)
            failures.Add("Otp:HmacSecret must be configured with at least 32 bytes of secret material.");

        if (Length is < 6 or > 12)
            failures.Add("Otp:Length must be between 6 and 12 digits.");
        if (ExpiryMinutes is < 1 or > 30)
            failures.Add("Otp:ExpiryMinutes must be between 1 and 30.");
        if (ResendCooldownSeconds < 1)
            failures.Add("Otp:ResendCooldownSeconds must be positive.");
        if (MaxAttempts is < 1 or > 5)
            failures.Add("Otp:MaxAttempts must be between 1 and 5.");

        return failures;
    }
}

public sealed class OtpOptionsValidator : IValidateOptions<OtpOptions>
{
    public ValidateOptionsResult Validate(string? name, OtpOptions options)
    {
        var failures = options.Validate();
        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}
