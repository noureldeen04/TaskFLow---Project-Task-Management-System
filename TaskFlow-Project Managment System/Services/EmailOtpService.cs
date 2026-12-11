using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

public enum OtpRequestOutcome
{
    Sent,
    Cooldown,
    RateLimited,
    AlreadyConfirmed,
    Failed
}

public enum OtpVerificationOutcome
{
    Success,
    Invalid,
    ExpiredOrUsed,
    TooManyAttempts,
    AlreadyConfirmed,
    Failed
}

/// <summary>
/// Issues and verifies the 6-digit registration and password-recovery email codes. The OTP
/// itself is never persisted or logged. Only an HMAC-SHA256 digest bound to the user, purpose
/// and expiry is stored, inside the existing Identity AspNetUserTokens table. Attempts and
/// resend counters are persisted with that state, and are mutated inside serializable
/// transactions with row locks so concurrent requests cannot bypass limits. Registration and
/// password recovery use separate purposes, so a code issued for one flow can never verify the
/// other.
/// </summary>
public sealed class EmailOtpService(
    WorkFlowContext db,
    IAccountEmailSender emailSender,
    IOptions<OtpOptions> options,
    ILogger<EmailOtpService> logger)
{
    public const string RegistrationPurpose = "Registration";
    public const string PasswordRecoveryPurpose = "PasswordRecovery";
    private const string Provider = "TaskFlow.EmailOtp";
    private const int MaxAttempts = 5;
    private const int DailyLimitPerAccount = 10;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    private const int SecondsPerDay = 86_400;

    public Task<OtpRequestOutcome> RequestRegistrationCodeAsync(User user, CancellationToken cancellationToken = default)
    {
        if (user.EmailConfirmed) return Task.FromResult(OtpRequestOutcome.AlreadyConfirmed);
        return RequestCodeAsync(user, RegistrationPurpose, requireUnconfirmedEmail: true, cancellationToken);
    }

    public Task<OtpRequestOutcome> RequestPasswordRecoveryCodeAsync(User user, CancellationToken cancellationToken = default) =>
        RequestCodeAsync(user, PasswordRecoveryPurpose, requireUnconfirmedEmail: false, cancellationToken);

    private async Task<OtpRequestOutcome> RequestCodeAsync(
        User user,
        string purpose,
        bool requireUnconfirmedEmail,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return OtpRequestOutcome.Failed;

        var now = DateTimeOffset.UtcNow;
        var nowUnix = now.ToUnixTimeSeconds();
        var day = nowUnix / SecondsPerDay;

        string code;
        long expiresUtc;
        string hash;
        int dailyCount;

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var token = await LoadForUpdateAsync(user.Id, purpose, cancellationToken);

            if (requireUnconfirmedEmail)
            {
                // Re-read the confirmation state after acquiring the OTP row lock. A concurrent
                // successful verification must not be followed by a stale "send another code" action.
                var emailConfirmed = await db.Users
                    .Where(candidate => candidate.Id == user.Id)
                    .Select(candidate => candidate.EmailConfirmed)
                    .SingleOrDefaultAsync(cancellationToken);
                if (emailConfirmed) return OtpRequestOutcome.AlreadyConfirmed;
            }

            var previous = token is null ? null : TryParse(token.Value);

            if (previous is not null)
            {
                if (previous.LastSentUtc > now.Add(-ResendCooldown).ToUnixTimeSeconds())
                    return OtpRequestOutcome.Cooldown;

                var previousDay = previous.DailyDay;
                var previousCount = previousDay == day ? previous.DailyCount : 0;
                if (previousCount >= DailyLimitPerAccount)
                    return OtpRequestOutcome.RateLimited;

                dailyCount = previousCount + 1;
            }
            else
            {
                dailyCount = 1;
            }

            expiresUtc = now.Add(Lifetime).ToUnixTimeSeconds();
            code = GenerateCode();
            hash = ComputeHash(user.Id, purpose, expiresUtc, code);

            var state = JsonSerializer.Serialize(new OtpState(hash, expiresUtc, 0, nowUnix, dailyCount, day));
            if (token is null)
            {
                db.UserTokens.Add(new IdentityUserToken<int>
                {
                    UserId = user.Id,
                    LoginProvider = Provider,
                    Name = purpose,
                    Value = state
                });
            }
            else
            {
                token.Value = state;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            // Another request inserted the same token row first. Treat it as the cooldown winner.
            return OtpRequestOutcome.Cooldown;
        }
        catch (DbUpdateException exception) when (IsDeadlock(exception))
        {
            logger.LogWarning("A verification-code request serialization conflict occurred for user {UserId}.", user.Id);
            return OtpRequestOutcome.Failed;
        }

        try
        {
            await emailSender.SendAsync(
                user.Email,
                purpose == PasswordRecoveryPurpose ? "Your TaskFlow password reset code" : "Your TaskFlow verification code",
                BuildEmailBody(code, purpose),
                cancellationToken);
            return OtpRequestOutcome.Sent;
        }
        catch (Exception exception)
        {
            // Never log the OTP or the email body. The persisted code remains usable, and the
            // user can request a fresh code after the cooldown if delivery failed.
            logger.LogError(
                "Registration or recovery verification email was not accepted for user {UserId}. Failure type: {FailureType}.",
                user.Id,
                exception.GetType().Name);
            return OtpRequestOutcome.Failed;
        }
    }

    public Task<OtpVerificationOutcome> VerifyRegistrationCodeAsync(
        User user,
        string code,
        CancellationToken cancellationToken = default) =>
        VerifyCodeAsync(user, RegistrationPurpose, code, confirmEmailOnSuccess: true, cancellationToken);

    public Task<OtpVerificationOutcome> VerifyPasswordRecoveryCodeAsync(
        User user,
        string code,
        CancellationToken cancellationToken = default) =>
        VerifyCodeAsync(user, PasswordRecoveryPurpose, code, confirmEmailOnSuccess: false, cancellationToken);

    private async Task<OtpVerificationOutcome> VerifyCodeAsync(
        User user,
        string purpose,
        string code,
        bool confirmEmailOnSuccess,
        CancellationToken cancellationToken)
    {
        if (!IsSixDigitCode(code)) return OtpVerificationOutcome.Invalid;

        var now = DateTimeOffset.UtcNow;

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var token = await LoadForUpdateAsync(user.Id, purpose, cancellationToken);
            if (token is null) return OtpVerificationOutcome.ExpiredOrUsed;

            var state = TryParse(token.Value);
            if (state is null)
            {
                db.UserTokens.Remove(token);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return OtpVerificationOutcome.ExpiredOrUsed;
            }

            if (state.ExpiresUtc <= now.ToUnixTimeSeconds() || state.Attempts >= MaxAttempts)
            {
                // Keep the persisted row so the resend cooldown and per-account daily counter
                // survive an expired/exhausted code. The code itself is already unusable.
                return OtpVerificationOutcome.ExpiredOrUsed;
            }

            var expectedHash = ComputeHash(user.Id, purpose, state.ExpiresUtc, code);
            if (!FixedTimeEquals(expectedHash, state.Hash))
            {
                // Persist the attempt counter even for the final failed attempt, so exhausting an
                // OTP cannot silently reset the resend cooldown or daily limit.
                var attempts = state.Attempts + 1;
                token.Value = JsonSerializer.Serialize(state with { Attempts = attempts });
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return attempts >= MaxAttempts
                    ? OtpVerificationOutcome.TooManyAttempts
                    : OtpVerificationOutcome.Invalid;
            }

            if (confirmEmailOnSuccess)
            {
                var emailConfirmed = await db.Users
                    .Where(candidate => candidate.Id == user.Id)
                    .Select(candidate => candidate.EmailConfirmed)
                    .SingleOrDefaultAsync(cancellationToken);
                if (emailConfirmed)
                {
                    db.UserTokens.Remove(token);
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return OtpVerificationOutcome.AlreadyConfirmed;
                }

                // Invalidate the code and confirm the email in the same transaction. This makes the
                // code single-use and prevents two concurrent successful verifications.
                db.UserTokens.Remove(token);
                user.EmailConfirmed = true;
            }
            else
            {
                // Password recovery proves email ownership but must never confirm an email
                // address or otherwise change the account. Only the single-use code is consumed.
                db.UserTokens.Remove(token);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return OtpVerificationOutcome.Success;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent account update won the race; the transaction rolled back and the
            // code remains single-use and unconfirmed from this request's perspective.
            return OtpVerificationOutcome.Failed;
        }
        catch (DbUpdateException exception) when (IsDeadlock(exception))
        {
            logger.LogWarning("A verification-code verification serialization conflict occurred for user {UserId}.", user.Id);
            return OtpVerificationOutcome.Failed;
        }
    }

    private Task<IdentityUserToken<int>?> LoadForUpdateAsync(
        int userId,
        string purpose,
        CancellationToken cancellationToken)
    {
        return db.UserTokens
            .FromSqlInterpolated($"SELECT * FROM AspNetUserTokens WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId} AND LoginProvider = {Provider} AND Name = {purpose}")
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static OtpState? TryParse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        try
        {
            return JsonSerializer.Deserialize<OtpState>(value);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string ComputeHash(int userId, string purpose, long expiresUtc, string code)
    {
        var secret = options.Value.HmacSecret;
        var payload = Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{userId}\n{purpose}\n{expiresUtc}\n{code}"));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(payload));
    }

    private static bool FixedTimeEquals(string expected, string actual)
    {
        try
        {
            var expectedBytes = Convert.FromBase64String(expected);
            var actualBytes = Convert.FromBase64String(actual);
            return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string GenerateCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    private static bool IsSixDigitCode(string code) =>
        !string.IsNullOrEmpty(code) && code.Length == 6 && code.All(char.IsAsciiDigit);

    private static string BuildEmailBody(string code, string purpose)
    {
        var safeCode = System.Net.WebUtility.HtmlEncode(code);
        var heading = purpose == PasswordRecoveryPurpose
            ? "Reset your TaskFlow password"
            : "Verify your email address";
        var lead = purpose == PasswordRecoveryPurpose
            ? "Use the 6-digit code below to continue resetting your TaskFlow password."
            : "Use the 6-digit code below to finish creating your TaskFlow account.";
        var title = purpose == PasswordRecoveryPurpose
            ? "Reset your TaskFlow password"
            : "Verify your TaskFlow email";
        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>{{title}}</title>
            </head>
            <body style="margin:0;padding:0;background:#f4f6f8;font-family:Arial,Helvetica,sans-serif;color:#1f2937;">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f4f6f8;padding:24px 12px;">
                <tr>
                  <td align="center">
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:520px;background:#ffffff;border-radius:16px;border:1px solid #e5e7eb;padding:32px;">
                      <tr>
                        <td>
                          <div style="font-size:13px;font-weight:700;letter-spacing:.12em;text-transform:uppercase;color:#4f46e5;">TaskFlow</div>
                          <h1 style="margin:16px 0 8px;font-size:24px;line-height:1.25;color:#111827;">{{heading}}</h1>
                          <p style="margin:0 0 20px;font-size:15px;line-height:1.6;color:#4b5563;">{{lead}}</p>
                          <div style="margin:0 0 20px;padding:18px 12px;text-align:center;background:#f5f3ff;border:1px solid #ddd6fe;border-radius:12px;font-size:34px;font-weight:700;letter-spacing:10px;color:#3730a3;">{{safeCode}}</div>
                          <p style="margin:0 0 12px;font-size:15px;line-height:1.6;color:#4b5563;">This code expires in <strong>5 minutes</strong>.</p>
                          <p style="margin:0 0 20px;font-size:15px;line-height:1.6;color:#b91c1c;"><strong>Do not share this code with anyone.</strong> TaskFlow will never ask you for it.</p>
                          <p style="margin:0;font-size:13px;line-height:1.6;color:#6b7280;">If you did not request this email, you can safely ignore it.</p>
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        InnerExceptions(exception).Any(inner => inner is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => error.Number is 2601 or 2627));

    private static bool IsDeadlock(Exception exception) =>
        InnerExceptions(exception).Any(inner => inner is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => error.Number == 1205));

    private static IEnumerable<Exception> InnerExceptions(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            yield return current;
    }

    private sealed record OtpState(
        string Hash,
        long ExpiresUtc,
        int Attempts,
        long LastSentUtc,
        int DailyCount,
        long DailyDay);
}
