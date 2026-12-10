using System.ComponentModel.DataAnnotations;

namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed class RegisterViewModel
{
    public bool Invited { get; set; }

    [Required, EmailAddress, StringLength(250)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string FullName { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = string.Empty;

}

public sealed class LoginViewModel
{
    public bool Invited { get; set; }

    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

public sealed class ForgotPasswordViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;
}

public sealed class ResendVerificationViewModel
{
    [Required, EmailAddress, StringLength(250)]
    public string Email { get; set; } = string.Empty;
}

public sealed class VerifyEmailViewModel
{
    [Required]
    public string Ticket { get; set; } = string.Empty;

    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code from the email.")]
    [Display(Name = "Verification code")]
    public string Code { get; set; } = string.Empty;
}

public sealed class PasswordRecoveryOtpViewModel
{
    [Required, StringLength(6, MinimumLength = 6), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code from the email.")]
    [Display(Name = "Verification code")]
    public string Code { get; set; } = string.Empty;
}

public sealed class ResetPasswordViewModel
{
    [Required, DataType(DataType.Password)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "The password and confirmation password do not match.")]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public sealed class WorkspaceInvitationViewModel
{
    [Required, EmailAddress, StringLength(250)]
    public string Email { get; set; } = string.Empty;
}
