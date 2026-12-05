using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>
/// Uses the standard Identity password format but does not silently replace stored hashes
/// after a successful verification. Password changes remain explicit through the reset flow.
/// </summary>
public sealed class NonRehashingPasswordHasher(IOptions<PasswordHasherOptions> options) : IPasswordHasher<User>
{
    private readonly PasswordHasher<User> _inner = new(options);

    public string HashPassword(User user, string password) => _inner.HashPassword(user, password);

    public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
    {
        var result = _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        return result == PasswordVerificationResult.SuccessRehashNeeded
            ? PasswordVerificationResult.Success
            : result;
    }
}
