using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using System.Linq.Expressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.DataProtection;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Extensions;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public class ProductionFormTests
{
    private static readonly TokenQueryInterceptor TokenQueries = new();
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccountFormsUsePersistentPrivateKeys(bool withCertificate)
    {
        var root = Directory.CreateTempSubdirectory("taskflow-forms-");
        try
        {
            var site = root.CreateSubdirectory("wwwroot");
            var configPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../TaskFlow-Project Managment System/appsettings.Production.json"));
            File.Copy(configPath, Path.Combine(site.FullName, "appsettings.Production.json"));
            var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            if (withCertificate)
            {
                using var rsa = RSA.Create(2048);
                var request = new CertificateRequest("CN=Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
                var folder = root.CreateSubdirectory("private/certs");
                File.WriteAllBytes(Path.Combine(folder.FullName, "taskflow.pfx"), cert.Export(X509ContentType.Pfx, password));
            }
            string? token = null;
            var cookies = new CookieContainer();
            var loginCookies = new CookieContainer();
            for (var run = 0; run < 2; run++)
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = "Production",
                    ContentRootPath = site.FullName,
                    ApplicationName = typeof(EmailOtpService).Assembly.GetName().Name
                });
                builder.WebHost.UseTestServer();
                if (withCertificate) builder.Configuration["DataProtection:CertificatePassword"] = password;
                builder.Services.AddWebServices();
                builder.Services.AddPersistentDataProtection(builder.Configuration, builder.Environment);
                builder.Services.AddDbContext<WorkFlowContext>(o => o.UseInMemoryDatabase(root.Name)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                    .AddInterceptors(TokenQueries));
                builder.Services.AddIdentityServices(builder.Environment);
                builder.Services.AddEmailServices();
                builder.Services.AddSingleton<IAccountEmailSender, CollaborationFixture.FixtureEmailSender>();
                builder.Configuration["Otp:HmacSecret"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                builder.Services.AddOtpServices(builder.Configuration);
                builder.Services.AddApplicationServices();
                await using var app = builder.Build();
                app.UseAccountHttps();
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapControllerRoute("default", "{controller}/{action}");
                await app.StartAsync();
                using var client = app.GetTestClient();
                client.BaseAddress = new Uri("https://localhost");
                using var redirect = await client.GetAsync("http://localhost/Account/ForgotPassword");
                Assert.Equal(HttpStatusCode.TemporaryRedirect, redirect.StatusCode);
                Assert.Equal("https://localhost/Account/ForgotPassword", redirect.Headers.Location?.AbsoluteUri);
                foreach (var action in new[] { "Login", "Register", "ForgotPassword", "ResendVerification" })
                    Assert.Contains("__RequestVerificationToken", await client.GetStringAsync("/Account/" + action));

                var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("restart-test");
                if (token is null) token = protector.Protect("value");
                else Assert.Equal("value", protector.Unprotect(token));
                var key = Assert.Single(Directory.GetFiles(Path.Combine(root.FullName, "private", "keys"), "key-*.xml"));
                if (withCertificate) Assert.Contains("encryptedSecret", File.ReadAllText(key));

                if (run == 0)
                {
                    using var recovery = await Submit(client, cookies, "ForgotPassword",
                        new() { ["Email"] = "unknown@example.invalid" });
                    Assert.Equal("/Account/VerifyRecoveryCode", recovery.Headers.Location?.OriginalString);
                    var pending = cookies.GetCookies(new Uri(client.BaseAddress, "/Account/VerifyRecoveryCode"))["TaskFlow.RecoveryEmail"];
                    Assert.True(pending is { Secure: true, HttpOnly: true });
                }
                using var codePage = await Send(client, cookies, "VerifyRecoveryCode");
                codePage.EnsureSuccessStatusCode();
                var html = await codePage.Content.ReadAsStringAsync();
                Assert.Contains("name=\"Code\"", html);
                Assert.Contains("autofocus", html);
                using var missing = await client.GetAsync("/Account/VerifyRecoveryCode");
                Assert.Equal("/Account/ForgotPassword", missing.Headers.Location?.OriginalString);
                using var unauthorized = await client.GetAsync("/Account/ResetPassword");
                Assert.Equal(HttpStatusCode.Redirect, unauthorized.StatusCode);
                if (run == 0) await CheckLogin(app, client, loginCookies);
                using var followup = await Send(client, loginCookies, "Login");
                Assert.Equal(HttpStatusCode.Redirect, followup.StatusCode);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static async Task CheckLogin(WebApplication app, HttpClient client, CookieContainer jar)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        const string email = "login@example.invalid";
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "Aa1!";
        Assert.True((await users.CreateAsync(new User { FullName = "Test", Email = email, UserName = email,
            EmailConfirmed = true }, password)).Succeeded);
        using var recovery = await Submit(client, jar, "ForgotPassword", new() { ["Email"] = email });
        Assert.Equal("/Account/VerifyRecoveryCode", recovery.Headers.Location?.OriginalString);
        var mail = Assert.IsType<CollaborationFixture.FixtureEmailSender>(app.Services.GetRequiredService<IAccountEmailSender>());
        Assert.Single(mail.Messages);
        using var resend = await Submit(client, jar, "ForgotPassword", new() { ["Email"] = email });
        Assert.Single(mail.Messages);
        var code = Regex.Match(mail.Messages[0].Html, @">([0-9]{6})</div>").Groups[1].Value;
        using var verify = await Submit(client, jar, "VerifyRecoveryCode", new() { ["Code"] = code });
        Assert.Equal("/Account/ResetPassword", verify.Headers.Location?.OriginalString);
        var newPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "Aa1!";
        using var reset = await Submit(client, jar, "ResetPassword",
            new() { ["NewPassword"] = newPassword, ["ConfirmPassword"] = newPassword });
        Assert.Equal("/Account/Login", reset.Headers.Location?.OriginalString);
        using var login = await Submit(client, jar, "Login",
            new() { ["Email"] = email, ["Password"] = newPassword, ["ReturnUrl"] = "/Home/Index" });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var cookie = jar.GetCookies(client.BaseAddress!)[".AspNetCore.Identity.Application"];
        Assert.True(cookie is { Secure: true, HttpOnly: true });
    }

    // The in-memory provider cannot translate SQL Server row locks. Match only the
    // two token queries and keep their complete composite-key filter in this test.
    private sealed class TokenQueryInterceptor : ExpressionVisitor, IQueryExpressionInterceptor
    {
        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
            => Visit(queryExpression);

        protected override Expression VisitExtension(Expression node)
        {
            if (node is not Microsoft.EntityFrameworkCore.Query.Internal.FromSqlQueryRootExpression sql ||
                !sql.Sql.StartsWith("SELECT * FROM AspNetUserTokens WITH (UPDLOCK, HOLDLOCK)"))
                return base.VisitExtension(node);
            var token = Expression.Parameter(typeof(IdentityUserToken<int>));
            Expression Matches(string property, int index)
            {
                var member = Expression.Property(token, property);
                var value = Expression.ArrayIndex(sql.Argument, Expression.Constant(index));
                return Expression.Equal(member, Expression.Convert(value, member.Type));
            }
            var match = Expression.Lambda<Func<IdentityUserToken<int>, bool>>(
                Expression.AndAlso(Matches("UserId", 0), Expression.AndAlso(Matches("LoginProvider", 1), Matches("Name", 2))), token);
            return Expression.Call(typeof(Queryable), nameof(Queryable.Where), [typeof(IdentityUserToken<int>)],
                new EntityQueryRootExpression(sql.EntityType), Expression.Quote(match));
        }
    }

    private static async Task<HttpResponseMessage> Submit(HttpClient client, CookieContainer jar, string action,
        Dictionary<string, string> fields)
    {
        using var page = await Send(client, jar, action);
        var html = await page.Content.ReadAsStringAsync();
        fields["__RequestVerificationToken"] = Regex.Match(html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return await Send(client, jar, action, new FormUrlEncodedContent(fields));
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, CookieContainer jar, string action,
        HttpContent? content = null)
    {
        var uri = new Uri(client.BaseAddress!, "/Account/" + action);
        using var request = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, uri) { Content = content };
        request.Headers.TryAddWithoutValidation("Cookie", jar.GetCookieHeader(uri));
        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var value in values) jar.SetCookies(uri, value);
        return response;
    }
}
