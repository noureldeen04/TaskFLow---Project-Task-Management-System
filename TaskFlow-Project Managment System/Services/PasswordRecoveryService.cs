using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

public enum PasswordResetOutcome
{
    Success,
    InvalidAuthorization,
    PasswordRejected,
    Failed
}

public sealed record PasswordResetResult(PasswordResetOutcome Outcome, IReadOnlyList<string> Errors)
{
    public static PasswordResetResult Succeeded() => new(PasswordResetOutcome.Success, Array.Empty<string>());
    public static PasswordResetResult Invalid() => new(PasswordResetOutcome.InvalidAuthorization, Array.Empty<string>());
    public static PasswordResetResult Rejected(IEnumerable<string> errors) =>
        new(PasswordResetOutcome.PasswordRejected, errors.ToArray());
    public static PasswordResetResult Failed() => new(PasswordResetOutcome.Failed, Array.Empty<string>());
}

public sealed record PasswordRecoveryAuthorization(string Nonce, DateTimeOffset ExpiresUtc);

/// <summary>
/// Issues and consumes the short-lived authorization that allows a user to choose a new password
/// after proving ownership of the account email with an OTP. The authorization is a random nonce
/// carried only inside a protected, HttpOnly cookie (never in a URL). Server-side state keeps only
/// an HMAC-SHA256 digest bound to the user, purpose and expiry, in the existing Identity
/// AspNetUserTokens table. Consumption and password reset happen inside one serializable
/// transaction with a row lock, so the authorization is single-use even under concurrent requests.
/// </summary>
public sealed class PasswordRecoveryService(
    WorkFlowContext db,
    UserManager<User> userManager,
    IOptions<OtpOptions> options,
    ILogger<PasswordRecoveryService> logger)
{
    private const string Provider = "TaskFlow.PasswordRecovery";
    private const string Name = "Authorization";
    private const string AuthorizationPurpose = "PasswordRecoveryAuthorization";
    private const int NonceBytes = 32;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public async Task<PasswordRecoveryAuthorization> CreateAuthorizationAsync(
        User user,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var expiresUtc = now.Add(Lifetime).ToUnixTimeSeconds();
        var nonce = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(NonceBytes));
        var hash = ComputeHash(user.Id, expiresUtc, nonce);
        var state = JsonSerializer.Serialize(new AuthorizationState(hash, expiresUtc));

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var token = await LoadForUpdateAsync(user.Id, cancellationToken);
        if (token is null)
        {
            db.UserTokens.Add(new IdentityUserToken<int>
            {
                UserId = user.Id,
                LoginProvider = Provider,
                Name = Name,
                Value = state
            });
        }
        else
        {
            // Overwriting invalidates any previously issued authorization for this account.
            token.Value = state;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PasswordRecoveryAuthorization(nonce, DateTimeOffset.FromUnixTimeSeconds(expiresUtc));
    }

    public async Task<bool> IsAuthorizationValidAsync(
        User user,
        string nonce,
        CancellationToken cancellationToken = default)
    {
        if (!IsWellFormedNonce(nonce)) return false;

        var value = await db.UserTokens
            .AsNoTracking()
            .Where(token => token.UserId == user.Id && token.LoginProvider == Provider && token.Name == Name)
            .Select(token => token.Value)
            .SingleOrDefaultAsync(cancellationToken);

        var state = TryParse(value);
        return state is not null &&
               state.ExpiresUtc > DateTimeOffset.UtcNow.ToUnixTimeSeconds() &&
               FixedTimeEquals(ComputeHash(user.Id, state.ExpiresUtc, nonce), state.Hash);
    }

    public async Task<PasswordResetResult> ResetPasswordAsync(
        User user,
        string nonce,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (!IsWellFormedNonce(nonce)) return PasswordResetResult.Invalid();

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var token = await LoadForUpdateAsync(user.Id, cancellationToken);
            if (token is null) return PasswordResetResult.Invalid();

            var state = TryParse(token.Value);
            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (state is null)
            {
                db.UserTokens.Remove(token);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return PasswordResetResult.Invalid();
            }

            if (state.ExpiresUtc <= nowUnix)
            {
                db.UserTokens.Remove(token);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return PasswordResetResult.Invalid();
            }

            if (!FixedTimeEquals(ComputeHash(user.Id, state.ExpiresUtc, nonce), state.Hash))
                return PasswordResetResult.Invalid();

            // Use Identity's own reset-token mechanism. The token is generated and consumed inside
            // this authorized request, so it is never stored or exposed to the browser.
            var identityToken = await userManager.GeneratePasswordResetTokenAsync(user);
            var resetResult = await userManager.ResetPasswordAsync(user, identityToken, newPassword);
            if (!resetResult.Succeeded)
                return PasswordResetResult.Rejected(resetResult.Errors.Select(error => error.Description));

            // Consume the authorization in the same transaction as the password change. A second
            // concurrent request waits on the row lock and then finds no authorization.
            db.UserTokens.Remove(token);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return PasswordResetResult.Succeeded();
        }
        catch (DbUpdateConcurrencyException)
        {
            return PasswordResetResult.Failed();
        }
        catch (DbUpdateException exception) when (IsDeadlock(exception))
        {
            logger.LogWarning("A password-recovery serialization conflict occurred for user {UserId}.", user.Id);
            return PasswordResetResult.Failed();
        }
    }

    private Task<IdentityUserToken<int>?> LoadForUpdateAsync(int userId, CancellationToken cancellationToken)
    {
        return db.UserTokens
            .FromSqlInterpolated($"SELECT * FROM AspNetUserTokens WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId} AND LoginProvider = {Provider} AND Name = {Name}")
            .SingleOrDefaultAsync(cancellationToken);
    }

    private string ComputeHash(int userId, long expiresUtc, string nonce)
    {
        var secret = options.Value.HmacSecret;
        var payload = Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{userId}\n{AuthorizationPurpose}\n{expiresUtc}\n{nonce}"));
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(payload));
    }

    private static bool IsWellFormedNonce(string nonce)
    {
        try
        {
            return WebEncoders.Base64UrlDecode(nonce).Length == NonceBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool FixedTimeEquals(string expected, string actual)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromBase64String(expected),
                Convert.FromBase64String(actual));
        }
        catch (Exception exception) when (exception is FormatException or ArgumentNullException)
        {
            return false;
        }
    }

    private static AuthorizationState? TryParse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        try
        {
            return JsonSerializer.Deserialize<AuthorizationState>(value);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsDeadlock(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql &&
                sql.Errors.Cast<SqlError>().Any(error => error.Number == 1205))
                return true;
        }

        return false;
    }

    private sealed record AuthorizationState(string Hash, long ExpiresUtc);
}
