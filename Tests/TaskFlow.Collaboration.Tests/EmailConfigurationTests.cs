using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Extensions;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public class EmailConfigurationTests
{
    [Fact]
    public async Task MissingCredentialsFailOnlyWhenSending()
    {
        const string json = """
            {"SmtpSettings":{"Host":"smtp.example.invalid","Port":2525,"EnableSsl":true,
             "SenderEmail":"sender@example.invalid","SenderName":"Test sender","Username":"","Password":""}}
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var config = new ConfigurationBuilder().AddJsonStream(stream).Build();
        using var provider = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(config)
            .AddEmailServices().BuildServiceProvider();
        var sender = provider.GetRequiredService<IAccountEmailSender>();
        var smtp = provider.GetRequiredService<IOptions<SmtpEmailOptions>>().Value;
        Assert.Equal("smtp.example.invalid", smtp.Host);
        Assert.Equal(2525, smtp.Port);
        Assert.Equal("Test sender", smtp.SenderName);
        Assert.Equal("sender@example.invalid", smtp.SenderEmail);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync("recipient@example.invalid", "Test", "Test"));
        Assert.Contains("SmtpSettings:Username", error.Message);
        Assert.Contains("SmtpSettings:Password", error.Message);
    }

    [Fact]
    public void ConfiguredCodesPreservePurposeBoundHmac()
    {
        // Ephemeral test input only. Never load or change application secrets.
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var json = $$"""
            {"Otp":{"HmacSecret":"{{key}}","Length":8,"ExpiryMinutes":4,"ResendCooldownSeconds":90,"MaxAttempts":3} }
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var config = new ConfigurationBuilder().AddJsonStream(stream).Build();
        using var provider = new ServiceCollection().AddSingleton<IConfiguration>(config)
            .AddOtpServices(config).BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<OtpOptions>>();
        Assert.Equal(90, options.Value.ResendCooldownSeconds);
        Assert.Equal(3, options.Value.MaxAttempts);
        var service = new EmailOtpService(null!, null!, options, NullLogger<EmailOtpService>.Instance);
        T Call<T>(string name, params object[] args) =>
            (T)typeof(EmailOtpService).GetMethod(name, BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.NonPublic)!.Invoke(service, args)!;

        var code = Call<string>("GenerateCode");
        Assert.True(code.Length == 8 && code.All(char.IsAsciiDigit));
        Assert.True(Call<bool>("IsValidCode", code));
        Assert.False(Call<bool>("IsValidCode", code[..6]));
        foreach (var purpose in new[] { EmailOtpService.RegistrationPurpose, EmailOtpService.PasswordRecoveryPurpose })
        {
            var payload = Encoding.UTF8.GetBytes($"42\n{purpose}\n12345\n{code}");
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), payload);
            var digest = Call<string>("ComputeHash", 42, purpose, 12345L, code);
            Assert.True(Call<bool>("FixedTimeEquals", Convert.ToBase64String(expected), digest));
            Assert.False(Call<bool>("FixedTimeEquals", digest, Call<string>("ComputeHash", 43, purpose, 12345L, code)));
            Assert.True(Call<string>("BuildEmailBody", code, purpose).Contains("4 minutes"));
        }
    }
}
