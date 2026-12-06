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

    public IReadOnlyList<string> Validate()
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(HmacSecret) || Encoding.UTF8.GetByteCount(HmacSecret) < 32)
            failures.Add("Otp:HmacSecret must be configured with at least 32 bytes of secret material.");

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
