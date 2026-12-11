using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Extensions;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;
using TaskFlowProgram = TaskFlow_Project_Managment_System.Program;

namespace TaskFlow.Collaboration.Tests;

internal sealed class CollaborationFixture(WebApplication app, HttpClient client, string storageRoot) : IAsyncDisposable
{
    public WebApplication App { get; } = app;
    public HttpClient Client { get; } = client;
    public string StorageRoot { get; } = storageRoot;

    public static async Task<CollaborationFixture> CreateAsync(IInterceptor? interceptor = null, bool useKestrel = false,
        bool useIdentity = false, string? sqlConnection = null, Action<IServiceCollection>? configureServices = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"taskflow-fixture-{Guid.NewGuid():N}");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Attachments:StoragePath"] = directory;
        if (useKestrel) builder.WebHost.UseUrls("http://127.0.0.1:0");
        else builder.WebHost.UseTestServer();
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(TaskFlowProgram).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<WorkFlowContext>(options =>
        {
            if (sqlConnection is null)
                options.UseInMemoryDatabase(directory)
                    .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));
            else
                options.UseSqlServer(sqlConnection);
            if (interceptor is not null) options.AddInterceptors(interceptor);
        });
        if (useIdentity)
        {
            builder.Configuration["Application:PublicBaseUrl"] = "https://localhost";
            builder.Services.AddIdentity<User, IdentityRole<int>>(options => options.SignIn.RequireConfirmedEmail = true)
                .AddEntityFrameworkStores<WorkFlowContext>();
            builder.Services.ConfigureApplicationCookie(options =>
                options.Events.OnValidatePrincipal = SystemRoles.RefreshCookieRolesAsync);
            builder.Services.AddScoped<EmailOtpService>();
            builder.Services.AddScoped<PasswordRecoveryService>();
            builder.Services.AddSingleton<OtpRequestRateLimiter>();
            builder.Services.AddSingleton<IAccountEmailSender, FixtureEmailSender>();
        }
        else
        {
            builder.Services.AddIdentityCore<User>().AddRoles<IdentityRole<int>>().AddEntityFrameworkStores<WorkFlowContext>()
                .AddSignInManager(); // Profile "Delete my account" signs out like the real app.
            builder.Services.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("Fixture", _ => { })
                .AddCookie(IdentityConstants.ApplicationScheme);
            builder.Services.AddTransient<IAccountEmailSender, SmtpAccountEmailSender>();
        }
        builder.Services.AddAuthorization();
        builder.Services.AddMemoryCache();
        builder.Services.AddSignalR();
        // Same application services as the real app (Program.cs), so this list can't drift.
        // Background/hosted services (AddBackgroundServices) are left out on purpose.
        builder.Services.AddApplicationServices();
        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
        if (sqlConnection is null)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            db.Users.AddRange(new User { Id = 1, FullName = "Workspace Owner", Email = "owner@example.invalid" },
                new User { Id = 2, FullName = "Task Member", Email = "member@example.invalid", WorkspaceId = 10 },
                new User { Id = 3, FullName = "Workspace Admin", Email = "admin@example.invalid", WorkspaceId = 10 },
                new User { Id = 4, FullName = "Outside Member", Email = "outside@example.invalid", WorkspaceId = 20 },
                new User { Id = 5, FullName = "Second Member", Email = "second@example.invalid", WorkspaceId = 10 });
            db.WorkSpaces.AddRange(new WorkSpace { Id = 10, Name = "First workspace", OwnerId = 1 },
                new WorkSpace { Id = 20, Name = "Other workspace", OwnerId = 4 });
            db.Projects.AddRange(new Project { Id = 10, Name = "First project", WorkspaceId = 10, CreatedByUserId = 1 },
                new Project { Id = 20, Name = "Other project", WorkspaceId = 20, CreatedByUserId = 4 });
            db.Boards.AddRange(new Board { Id = 10, ProjectId = 10, Title = "First board" },
                new Board { Id = 20, ProjectId = 20, Title = "Other board" });
            db.BoardColumns.AddRange(new BoardColumn { Id = 10, BoardId = 10, Title = "To do" },
                new BoardColumn { Id = 20, BoardId = 20, Title = "To do" });
            db.Tasks.AddRange(new AllTask { Id = 1, Title = "Active fixture", ProjectId = 10, BoardColumnId = 10, CreatedByUserId = 1 },
                new AllTask { Id = 2, Title = "Archived fixture", ProjectId = 10, BoardColumnId = 10, CreatedByUserId = 1, IsArchived = true },
                new AllTask { Id = 3, Title = "Other fixture", ProjectId = 20, BoardColumnId = 20, CreatedByUserId = 4 });
            db.Comments.AddRange(new Comments { Id = 1, UserId = 2, TaskId = 1, Content = "Literal <b>old text</b>", CreatedAt = DateTime.UtcNow },
                new Comments { Id = 2, UserId = 4, TaskId = 3, Content = "Other comment", CreatedAt = DateTime.UtcNow });
            foreach (var user in db.Users.Local)
            {
                user.UserName = user.Email;
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                user.NormalizedUserName = user.Email?.ToUpperInvariant();
                user.NormalizedEmail = user.NormalizedUserName;
            }
            await db.SaveChangesAsync();
            await SystemRoles.InitializeAsync(app.Services.GetRequiredService<IServiceScopeFactory>());
        }
        await app.StartAsync();
        var client = useKestrel
            ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
                { BaseAddress = new Uri(app.Urls.Single()) }
            : app.GetTestClient();
        return new CollaborationFixture(app, client, directory);
    }

    public async Task AssignRoleAsync(int userId, string role)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await manager.FindByIdAsync(userId.ToString());
        Assert.NotNull(user);
        Assert.True((await SystemRoles.SetRoleAsync(manager, user, role)).Succeeded);
    }

    // Changes a workspace's owner the way the app does: OwnerId and the Owner Identity role move together.
    public async Task TransferOwnershipAsync(int workspaceId, int newOwnerId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var workspace = await db.WorkSpaces.FindAsync(workspaceId);
        Assert.NotNull(workspace);
        var previousOwner = await manager.FindByIdAsync(workspace.OwnerId.ToString());
        workspace.OwnerId = newOwnerId;
        await db.SaveChangesAsync();
        var newOwner = await manager.FindByIdAsync(newOwnerId.ToString());
        Assert.NotNull(newOwner);
        Assert.True((await SystemRoles.EnsureOwnerRoleAsync(manager, newOwner)).Succeeded);
        if (previousOwner is not null)
            Assert.True((await SystemRoles.RemoveOwnerRoleIfNoWorkspacesAsync(manager, db, previousOwner)).Succeeded);
    }

    public Task<HttpResponseMessage> SendAsync(string path, int? userId = 2, HttpContent? body = null) =>
        SendAsync(path, userId, body, cookie: null);

    public async Task<HttpResponseMessage> PostAsync(string path, Dictionary<string, string> fields, int userId = 2,
        string formPage = "/Task/Details/1", int? selectedWorkspaceId = null)
    {
        var (token, cookie) = await AntiforgeryAsync(userId, formPage);
        fields["__RequestVerificationToken"] = token;
        if (selectedWorkspaceId is int workspaceId)
            cookie += $"; {await IssueWorkspaceCookieAsync(workspaceId, userId)}";
        return await SendAsync(path, userId, new FormUrlEncodedContent(fields), cookie);
    }

    public async Task<string> IssueWorkspaceCookieAsync(int workspaceId, int userId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var original = accessor.HttpContext;
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Fixture"))
        };
        accessor.HttpContext = context;
        try
        {
            var workspaceAccess = scope.ServiceProvider.GetRequiredService<WorkspaceAccessService>();
            Assert.True(await workspaceAccess.TrySelectAsync(workspaceId));
            return Assert.Single(context.Response.Headers.SetCookie)!.Split(';')[0];
        }
        finally
        {
            accessor.HttpContext = original;
        }
    }

    public async Task<HttpResponseMessage> UploadAsync(MultipartFormDataContent body, int userId = 2)
    {
        var (token, cookie) = await AntiforgeryAsync(userId, "/Task/Details/1");
        body.Add(new StringContent(token), "__RequestVerificationToken");
        return await SendAsync("/Task/UploadAttachment", userId, body, cookie);
    }

    private async Task<(string Token, string Cookie)> AntiforgeryAsync(int userId, string formPage)
    {
        using var page = await SendAsync(formPage, userId);
        page.EnsureSuccessStatusCode();
        var html = await page.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        var cookie = page.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(".AspNetCore.Antiforgery.")).Split(';')[0];
        return (token, cookie);
    }

    public async Task<HttpResponseMessage> SendAsync(string path, int? userId, HttpContent? body, string? cookie)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path) { Content = body };
        if (userId.HasValue) request.Headers.Add("X-Fixture-User", userId.Value.ToString());
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        return await Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
        var directory = new DirectoryInfo(StorageRoot);
        var tempRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if (directory.Exists && directory.Parent?.FullName == tempRoot &&
            directory.Name.StartsWith("taskflow-fixture-", StringComparison.Ordinal)) directory.Delete(recursive: true);
    }

    internal sealed class FixtureEmailSender : IAccountEmailSender
    {
        public List<(string Recipient, string Html)> Messages { get; } = [];
        public Task SendAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            Messages.Add((recipient, htmlBody));
            return Task.CompletedTask;
        }
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Fixture-User", out var id)) return AuthenticateResult.NoResult();
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ToString()) };
            // Like the Identity cookie, carry the user's current roles so [Authorize(Roles = ...)] works.
            var users = Context.RequestServices.GetRequiredService<UserManager<User>>();
            if (await users.FindByIdAsync(id.ToString()) is { } user)
                claims.AddRange((await users.GetRolesAsync(user)).Select(role => new Claim(ClaimTypes.Role, role)));
            var identity = new ClaimsIdentity(claims, Scheme.Name);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
        }
    }
}
