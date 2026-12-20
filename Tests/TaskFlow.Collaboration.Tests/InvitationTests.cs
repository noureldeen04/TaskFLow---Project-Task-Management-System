using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class InvitationTests
{
    private const string InvitedEmail = "invitee@example.invalid";
    private const string Password = "Fixture-Password9!";
    private readonly CookieContainer cookies = new();
    private static readonly Uri Origin = new("https://localhost");

    [Fact]
    public async Task InviteeWithoutAnAccountReachesRegisterEvenFromAnOldLoginUrl()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        var link = await CreateLink(fixture);

        var register = await Follow(fixture, await Send(fixture, link));
        Assert.Contains("Create your account", register);
        Assert.Contains(InvitedEmail, register);

        var oldLogin = await Send(fixture, "/Account/Login?invited=true");
        Assert.StartsWith("/Account/Register", oldLogin.Headers.Location?.OriginalString);
        var staleSubmit = await PostForm(fixture, "/Account/Login", register,
            new() { ["Email"] = InvitedEmail, ["Password"] = Password });
        Assert.StartsWith("/Account/Register", staleSubmit.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task OwnerCanSendAndResendWhileOrdinaryMemberCannotManageInvites()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        const string managerEmail = "manager@example.invalid";
        var id = await CreateUser(fixture, managerEmail);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var user = await db.Users.FindAsync(id);
        user!.WorkspaceId = 10;
        await db.SaveChangesAsync();
        await SignIn(fixture, managerEmail);
        var form = await Follow(fixture, await Send(fixture, "/Account/ForgotPassword"));
        var fields = new Dictionary<string, string> { ["workspaceId"] = "10", ["email"] = InvitedEmail };
        var denied = await PostForm(fixture, "/WorkSpace/InviteMember", form, fields);
        Assert.Contains("AccessDenied", denied.Headers.Location?.OriginalString);
        Assert.False(await db.Set<WorkspaceInvitation>().AnyAsync());

        var workspace = await db.WorkSpaces.FindAsync(10);
        workspace!.OwnerId = id;
        await db.SaveChangesAsync();
        var sender = Assert.IsType<CollaborationFixture.FixtureEmailSender>(scope.ServiceProvider.GetRequiredService<IAccountEmailSender>());
        fixture.App.Configuration["Application:PublicBaseUrl"] = null;
        var missingOrigin = await PostForm(fixture, "/WorkSpace/InviteMember", form, fields);
        Assert.Contains("configure the invitation link address", await Follow(fixture, missingOrigin));
        var pendingId = await db.Set<WorkspaceInvitation>().Select(invitation => invitation.Id).SingleAsync();
        Assert.Empty(sender.Messages);

        var settingsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../TaskFlow-Project Managment System/appsettings.Production.json"));
        var production = new ConfigurationBuilder().AddJsonFile(settingsPath).Build();
        fixture.App.Configuration["Application:PublicBaseUrl"] = production["Application:PublicBaseUrl"];
        await PostForm(fixture, "/WorkSpace/InviteMember", form, fields);
        fields["email"] = InvitedEmail.ToUpperInvariant();
        await PostForm(fixture, "/WorkSpace/InviteMember", form, fields);
        var invitation = await db.Set<WorkspaceInvitation>().SingleAsync();
        Assert.Equal(pendingId, invitation.Id);
        Assert.Equal(id, invitation.InvitedByUserId);
        Assert.Equal(10, invitation.WorkspaceId);
        Assert.Equal(2, sender.Messages.Count);
        Assert.All(sender.Messages, message =>
        {
            Assert.Equal(InvitedEmail, message.Recipient);
            Assert.Contains("https://blinky.runasp.net/WorkSpace/OpenInvitation?token=", message.Html);
        });
        var details = await Follow(fixture, await Send(fixture, "/WorkSpace/Details/10"));
        Assert.Contains("<details class=\"workspace-pending-invitations\" open>", details);
        Assert.Contains("<h3>Invitations <i", details);
        Assert.Contains("Cancel invitation for " + invitation.Email, details);
        workspace.OwnerId = 1;
        await db.SaveChangesAsync();
        var cancel = await PostForm(fixture, "/WorkSpace/DeleteInvitation", form,
            new() { ["workspaceId"] = "10", ["id"] = invitation.Id.ToString() });
        Assert.Contains("AccessDenied", cancel.Headers.Location?.OriginalString);
        await db.Entry(invitation).ReloadAsync();
        Assert.Equal("Pending", invitation.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwitchRequiresConsentAndRoutesByStoredEmail(bool existing)
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        await CreateUser(fixture, "current@example.invalid");
        if (existing) await CreateUser(fixture, InvitedEmail);
        var link = await CreateLink(fixture);
        await SignIn(fixture, "current@example.invalid");

        var mismatch = await Follow(fixture, await Send(fixture, link));
        Assert.Contains("Switch account", mismatch);
        Assert.DoesNotContain("Accept invitation</button>", mismatch);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(fixture, "/WorkSpace/SwitchAccount",
            new() { ["proof"] = Field(mismatch, "proof") })).StatusCode);
        var wrongAccountPost = await PostForm(fixture, "/WorkSpace/AcceptInvitation", mismatch,
            new() { ["proof"] = Field(mismatch, "proof") });
        Assert.Contains("Switch account", await Follow(fixture, wrongAccountPost));

        var switched = await PostForm(fixture, "/WorkSpace/SwitchAccount", mismatch,
            new() { ["proof"] = Field(mismatch, "proof") });
        var auth = await Follow(fixture, switched);
        Assert.Contains(existing ? "Sign in to TaskFlow" : "Create your account", auth);
        Assert.Contains(InvitedEmail, auth);
        Assert.Contains("readonly", auth);
        Assert.DoesNotContain("Need to verify your email?", auth);

        if (!existing)
        {
            var fields = new Dictionary<string, string>
            {
                ["Email"] = "other@example.invalid", ["FullName"] = "New member",
                ["Password"] = Password, ["ConfirmPassword"] = Password, ["Invited"] = "true"
            };
            var rejected = await PostForm(fixture, "/Account/Register", auth, fields);
            Assert.Contains("Use the email address that received", await rejected.Content.ReadAsStringAsync());
            fields["Email"] = InvitedEmail.ToUpperInvariant();
            fields.Remove("Invited"); // The validated invitation cookie determines the signup path.
            var registered = await PostForm(fixture, "/Account/Register", auth, fields);
            Assert.StartsWith("/Account/VerifyEmail", registered.Headers.Location?.OriginalString);
            await using var scope = fixture.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
            var user = await db.Users.SingleAsync(u => u.Email == InvitedEmail);
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Assert.Equal(new[] { SystemRoles.User }, await manager.GetRolesAsync(user));
            Assert.False(user.EmailConfirmed);
            Assert.Null(user.WorkspaceId);
            Assert.False(await db.Users.AnyAsync(u => u.Email == "other@example.invalid"));
            var verification = await Follow(fixture, await Send(fixture, link));
            Assert.Contains("Finish registration", verification);
            Assert.Contains("Send a new code", verification);
            Assert.DoesNotContain("Accept invitation</button>", verification);
            var unconfirmed = await PostForm(fixture, "/Account/Login", verification, new() { ["Email"] = InvitedEmail, ["Password"] = Password });
            Assert.StartsWith("/Account/VerifyEmail", unconfirmed.Headers.Location?.OriginalString);
            Assert.Null(cookies.GetCookies(Origin)[".AspNetCore.Identity.Application"]);
            return;
        }

        var wrongEmail = await PostForm(fixture, "/Account/Login", auth,
            new() { ["Email"] = "current@example.invalid", ["Password"] = Password });
        Assert.Contains("Use the email address that received", await wrongEmail.Content.ReadAsStringAsync());
        var signedIn = await PostForm(fixture, "/Account/Login", auth, new()
        {
            ["Email"] = InvitedEmail, ["Password"] = Password, ["ReturnUrl"] = "/Home/Index"
        });
        var review = await Follow(fixture, signedIn);
        Assert.Contains("Accept invitation</button>", review);
        Assert.Contains("First workspace", review);
        Assert.Contains("Workspace Owner", review);
        Assert.Contains("Member", review);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(fixture, "/WorkSpace/AcceptInvitation", new() { ["proof"] = Field(review, "proof") })).StatusCode);
        await Send(fixture, "/WorkSpace/AcceptInvitation");
        await using var check = fixture.App.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.Null((await context.Users.AsNoTracking().SingleAsync(u => u.Email == InvitedEmail)).WorkspaceId);
        var fieldsToAccept = new Dictionary<string, string> { ["proof"] = Field(review, "proof"), ["role"] = "Admin", ["workspaceId"] = "20" };
        var requestedAdmin = await PostForm(fixture, "/WorkSpace/AcceptInvitation", review, fieldsToAccept);
        Assert.Equal(HttpStatusCode.BadRequest, requestedAdmin.StatusCode);
        fieldsToAccept.Remove("role");
        var accepted = await PostForm(fixture, "/WorkSpace/AcceptInvitation", review, fieldsToAccept);
        Assert.Contains("/WorkSpace/Details/10", accepted.Headers.Location?.OriginalString);
        await PostForm(fixture, "/WorkSpace/AcceptInvitation", review, fieldsToAccept);
        var member = await context.Users.AsNoTracking().SingleAsync(u => u.Email == InvitedEmail);
        Assert.Equal(10, member.WorkspaceId);
        Assert.Equal(new[] { SystemRoles.User }, await check.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
        Assert.Equal("Accepted", (await context.Set<WorkspaceInvitation>().SingleAsync()).Status);
        Assert.Contains("no longer available", await Follow(fixture, await Send(fixture, link)));
    }

    [Theory]
    [InlineData(20, true, "Pending")]
    [InlineData(20, false, "Pending")]
    [InlineData(10, false, "Accepted")]
    public async Task ExistingMembershipIsPreserved(int membership, bool ownsInvitedWorkspace, string expectedStatus)
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        var userId = await CreateUser(fixture, InvitedEmail);
        var link = await CreateLink(fixture);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var user = await db.Users.FindAsync(userId);
        user!.WorkspaceId = membership;
        if (ownsInvitedWorkspace) (await db.WorkSpaces.FindAsync(10))!.OwnerId = userId;
        await db.SaveChangesAsync();
        await SignIn(fixture, InvitedEmail);
        var review = await Follow(fixture, await Send(fixture, link));
        var response = await PostForm(fixture, "/WorkSpace/AcceptInvitation", review, new() { ["proof"] = Field(review, "proof") });
        if (expectedStatus == "Pending") Assert.Contains("different workspace", await Follow(fixture, response));
        db.ChangeTracker.Clear();
        var after = await db.Users.FindAsync(userId);
        Assert.Equal(membership, after!.WorkspaceId);
        Assert.Equal(ownsInvitedWorkspace ? userId : 1, (await db.WorkSpaces.FindAsync(10))!.OwnerId);
        Assert.Equal(expectedStatus, (await db.Set<WorkspaceInvitation>().SingleAsync()).Status);
    }

    [Fact]
    public async Task ExistingCookieRefreshesAfterPromotionAndLeavingThenInvitationJoinsAsUser()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        var userId = await CreateUser(fixture, InvitedEmail);
        await fixture.AssignRoleAsync(userId, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var member = (await db.Users.FindAsync(userId))!;
        member.WorkspaceId = 20;
        await db.SaveChangesAsync();

        await SignIn(fixture, InvitedEmail);
        var outside = await Send(fixture, "/WorkSpace/Details/10");
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        await fixture.AssignRoleAsync(userId, SystemRoles.Admin);
        using var gained = await Send(fixture, "/WorkSpace/Details/10");
        Assert.Equal(HttpStatusCode.OK, gained.StatusCode);
        Assert.Contains(gained.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(".AspNetCore.Identity.Application="));

        var home = await Follow(fixture, await Send(fixture, "/WorkSpace/Details/20"));
        await PostForm(fixture, "/WorkSpace/MyWorkspace", home, new());
        Assert.NotNull(cookies.GetCookies(Origin)["SelectedWorkspaceId"]);
        using var left = await PostForm(fixture, "/WorkSpace/LeaveWorkspace", home, new() { ["workspaceId"] = "20" });
        Assert.Equal("/WorkSpace", left.Headers.Location?.OriginalString);
        Assert.Null(cookies.GetCookies(Origin)["SelectedWorkspaceId"]);
        using var lost = await Send(fixture, "/WorkSpace/Details/10");
        Assert.Equal(HttpStatusCode.NotFound, lost.StatusCode);
        Assert.Contains(lost.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(".AspNetCore.Identity.Application="));
        Assert.NotNull(cookies.GetCookies(Origin)[".AspNetCore.Identity.Application"]);

        var link = await CreateLink(fixture);
        var review = await Follow(fixture, await Send(fixture, link));
        var accepted = await PostForm(fixture, "/WorkSpace/AcceptInvitation", review, new() { ["proof"] = Field(review, "proof") });
        Assert.Equal("/WorkSpace/Details/10", accepted.Headers.Location?.OriginalString);
        await db.Entry(member).ReloadAsync();
        Assert.Equal(10, member.WorkspaceId);
        Assert.Equal(new[] { SystemRoles.User }, await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(fixture, "/WorkSpace/Details/20")).StatusCode);
    }

    [Fact]
    public async Task OwnerCanDemoteInSettingsAndExistingMemberCookieLosesAdminWithoutLosingMembership()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        const string ownerEmail = "manage-owner@example.invalid";
        var ownerId = await CreateUser(fixture, ownerEmail);
        var memberId = await CreateUser(fixture, InvitedEmail);
        await fixture.AssignRoleAsync(memberId, SystemRoles.User);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var workspace = (await db.WorkSpaces.FindAsync(10))!;
        workspace.OwnerId = ownerId;
        var member = (await db.Users.FindAsync(memberId))!;
        member.WorkspaceId = 10;
        await db.SaveChangesAsync();

        var ownerCookies = new CookieContainer();
        await SignIn(fixture, ownerEmail, ownerCookies);
        await SignIn(fixture, InvitedEmail);
        var fields = new Dictionary<string, string> { ["workspaceId"] = "10", ["userId"] = memberId.ToString() };

        var settings = await Follow(fixture, await Send(fixture, "/WorkSpace/Settings/10", session: ownerCookies), ownerCookies);
        Assert.Contains("Promote to Admin", settings);
        using var promoted = await PostForm(fixture, "/WorkSpace/PromoteMember", settings, fields, ownerCookies);
        Assert.Equal("/WorkSpace/Settings/10", promoted.Headers.Location?.OriginalString);
        using var gained = await Send(fixture, "/WorkSpace/Details/20");
        Assert.Equal(HttpStatusCode.OK, gained.StatusCode);
        Assert.Contains(gained.Headers.GetValues("Set-Cookie"), value => value.StartsWith(".AspNetCore.Identity.Application="));

        settings = await Follow(fixture, await Send(fixture, "/WorkSpace/Settings/10", session: ownerCookies), ownerCookies);
        Assert.Contains("Demote to User", settings);
        using var demoted = await PostForm(fixture, "/WorkSpace/DemoteMember", settings, fields, ownerCookies);
        Assert.Equal("/WorkSpace/Settings/10", demoted.Headers.Location?.OriginalString);
        settings = await Follow(fixture, demoted, ownerCookies);
        Assert.Contains("Global Admin access was revoked.", settings);
        Assert.DoesNotContain("Demote to User", settings);
        Assert.Contains("Promote to Admin", settings);

        using var lost = await Send(fixture, "/WorkSpace/Details/20");
        Assert.Equal(HttpStatusCode.NotFound, lost.StatusCode);
        Assert.Contains(lost.Headers.GetValues("Set-Cookie"), value => value.StartsWith(".AspNetCore.Identity.Application="));
        Assert.Equal(HttpStatusCode.OK, (await Send(fixture, "/WorkSpace/Details/10")).StatusCode);
        await db.Entry(member).ReloadAsync();
        await db.Entry(workspace).ReloadAsync();
        Assert.Equal(10, member.WorkspaceId);
        Assert.Equal(ownerId, workspace.OwnerId);
        Assert.Equal(new[] { SystemRoles.User }, await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetRolesAsync(member));
    }

    [Theory]
    [InlineData("Canceled", 0)]
    [InlineData("Accepted", 0)]
    [InlineData("Pending", -8)]
    public async Task UnavailableLinkDoesNotDiscloseInvitedEmail(string status, int ageDays)
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        var link = await CreateLink(fixture);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var invitation = await db.Set<WorkspaceInvitation>().SingleAsync();
        invitation.Status = status;
        invitation.CreatedAt = invitation.CreatedAt.AddDays(ageDays);
        await db.SaveChangesAsync();
        var page = await Follow(fixture, await Send(fixture, link));
        Assert.Contains("no longer available", page);
        Assert.DoesNotContain(InvitedEmail, page);
    }

    private static async Task<int> CreateUser(CollaborationFixture fixture, string email)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User { Email = email, UserName = email, FullName = "Fixture user", EmailConfirmed = true };
        Assert.True((await manager.CreateAsync(user, Password)).Succeeded);
        return user.Id;
    }

    private static async Task<string> CreateLink(CollaborationFixture fixture)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var invitation = new WorkspaceInvitation { WorkspaceId = 10, InvitedByUserId = 1, Email = InvitedEmail, CreatedAt = DateTime.UtcNow };
        db.Add(invitation);
        await db.SaveChangesAsync();
        var token = scope.ServiceProvider.GetRequiredService<WorkspaceInvitationService>().CreateToken(invitation);
        return "/WorkSpace/OpenInvitation?token=" + Uri.EscapeDataString(token);
    }

    private async Task SignIn(CollaborationFixture fixture, string email, CookieContainer? session = null)
    {
        var page = await Follow(fixture, await Send(fixture, "/Account/Login", session: session), session);
        var response = await PostForm(fixture, "/Account/Login", page, new() { ["Email"] = email, ["Password"] = Password }, session);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static string Field(string html, string name)
    {
        var match = Regex.Match(html, $"name=\"{name}\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, $"Missing form field {name}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private Task<HttpResponseMessage> PostForm(CollaborationFixture fixture, string path, string page, Dictionary<string, string> fields,
        CookieContainer? session = null)
    {
        fields["__RequestVerificationToken"] = Field(page, "__RequestVerificationToken");
        return Send(fixture, path, fields, session);
    }

    private async Task<string> Follow(CollaborationFixture fixture, HttpResponseMessage response, CookieContainer? session = null)
    {
        for (var i = 0; response.StatusCode == HttpStatusCode.Redirect && i < 6; i++)
            response = await Send(fixture, response.Headers.Location!.OriginalString, session: session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<HttpResponseMessage> Send(CollaborationFixture fixture, string path, Dictionary<string, string>? fields = null,
        CookieContainer? session = null)
    {
        session ??= cookies;
        var uri = new Uri(Origin, path);
        using var request = new HttpRequestMessage(fields is null ? HttpMethod.Get : HttpMethod.Post, uri);
        request.Headers.TryAddWithoutValidation("Cookie", session.GetCookieHeader(uri));
        if (fields is not null) request.Content = new FormUrlEncodedContent(fields);
        var response = await fixture.Client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var headers))
            foreach (var header in headers) session.SetCookies(uri, header);
        return response;
    }
}
