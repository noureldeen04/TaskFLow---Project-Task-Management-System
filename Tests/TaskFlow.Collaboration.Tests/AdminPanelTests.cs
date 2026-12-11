using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class AdminPanelTests
{
    private const int AdminId = 3; // A member of workspace 10, made Admin in each test.
    private const string FormPage = "/Admin/Settings";

    private static async Task<CollaborationFixture> CreateAsync(bool useIdentity = false)
    {
        var fixture = await CollaborationFixture.CreateAsync(useIdentity: useIdentity);
        await fixture.AssignRoleAsync(AdminId, SystemRoles.Admin);
        await fixture.AssignRoleAsync(2, SystemRoles.User);
        return fixture;
    }

    private static Task<HttpResponseMessage> AdminPostAsync(CollaborationFixture fixture, string path, Dictionary<string, string> fields) =>
        fixture.PostAsync(path, fields, AdminId, FormPage);

    private static async Task<T> WithDbAsync<T>(CollaborationFixture fixture, Func<WorkFlowContext, Task<T>> read)
    {
        await using var scope = fixture.App.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<WorkFlowContext>());
    }

    [Theory]
    [InlineData("/Admin")]
    [InlineData("/Admin/Users")]
    [InlineData("/Admin/Teams")]
    [InlineData("/Admin/Subscriptions")]
    [InlineData("/Admin/Billing/10")]
    [InlineData("/Admin/Settings")]
    [InlineData("/Admin/Export")]
    public async Task OnlyAdminsCanOpenThePanel(string path)
    {
        await using var fixture = await CreateAsync();

        using var asAdmin = await fixture.SendAsync(path, AdminId);
        Assert.Equal(HttpStatusCode.OK, asAdmin.StatusCode);
        Assert.Contains("Admin Panel", await asAdmin.Content.ReadAsStringAsync());

        using var asUser = await fixture.SendAsync(path, 2);
        Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
    }

    [Fact]
    public async Task SidebarLinkIsShownToAdminsOnly()
    {
        await using var fixture = await CreateAsync();
        using var admin = await fixture.SendAsync("/Dashboard", AdminId);
        Assert.Contains("href=\"/Admin\"", await admin.Content.ReadAsStringAsync());
        using var user = await fixture.SendAsync("/Dashboard", 2);
        Assert.DoesNotContain("href=\"/Admin\"", await user.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AdminsCanLockUnlockPromoteAndDemoteOthersButNotThemselves()
    {
        await using var fixture = await CreateAsync();

        using (var locked = await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = "2", ["userAction"] = "Lock" }))
            Assert.Equal(HttpStatusCode.Redirect, locked.StatusCode);
        Assert.True(await WithDbAsync(fixture, db => db.Users.AnyAsync(user => user.Id == 2 && user.LockoutEnd > DateTimeOffset.UtcNow)));

        await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = "2", ["userAction"] = "Unlock" });
        Assert.False(await WithDbAsync(fixture, db => db.Users.AnyAsync(user => user.Id == 2 && user.LockoutEnd > DateTimeOffset.UtcNow)));

        await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = "2", ["userAction"] = "MakeAdmin" });
        using (var promoted = await fixture.SendAsync("/Admin", 2))
            Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = "2", ["userAction"] = "RemoveAdmin" });
        using (var demoted = await fixture.SendAsync("/Admin", 2))
            Assert.Equal(HttpStatusCode.Forbidden, demoted.StatusCode);

        await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = AdminId.ToString(), ["userAction"] = "Lock" });
        Assert.False(await WithDbAsync(fixture, db => db.Users.AnyAsync(user => user.Id == AdminId && user.LockoutEnd != null)));
        await AdminPostAsync(fixture, "/Admin/UserAction", new() { ["id"] = AdminId.ToString(), ["userAction"] = "RemoveAdmin" });
        using var stillAdmin = await fixture.SendAsync("/Admin", AdminId);
        Assert.Equal(HttpStatusCode.OK, stillAdmin.StatusCode);
    }

    [Fact]
    public async Task UsersPageSearchesByNameOrEmail()
    {
        await using var fixture = await CreateAsync();
        using var page = await fixture.SendAsync("/Admin/Users?q=outside", AdminId);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Outside Member", html);
        Assert.DoesNotContain("Second Member", html);
    }

    [Fact]
    public async Task SettingsShowTheMaintenanceBannerAndLimitUploads()
    {
        await using var fixture = await CreateAsync();
        using var saved = await AdminPostAsync(fixture, "/Admin/Settings", new()
        {
            ["AllowPublicRegistration"] = "true",
            ["MaxAttachmentSizeMb"] = "1",
            ["MaintenanceMessage"] = "Planned maintenance tonight",
            ["DefaultPlan"] = "Pro"
        });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        using var dashboard = await fixture.SendAsync("/Dashboard", 2);
        Assert.Contains("Planned maintenance tonight", await dashboard.Content.ReadAsStringAsync());

        async Task UploadTextAsync(int size, string name)
        {
            using var body = new MultipartFormDataContent();
            body.Add(new StringContent("1"), "taskId");
            body.Add(new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes(new string('a', size))), "file", name);
            using var upload = await fixture.UploadAsync(body);
        }

        await UploadTextAsync(500_000, "small.txt");   // Under the new 1 MB limit.
        await UploadTextAsync(1_200_000, "big.txt");   // Over it.
        Assert.Equal(["small.txt"], await WithDbAsync(fixture, db => db.Attachments.Select(item => item.FileName).ToListAsync()));

        using var invalid = await AdminPostAsync(fixture, "/Admin/Settings", new()
        {
            ["AllowPublicRegistration"] = "true", ["MaxAttachmentSizeMb"] = "500", ["DefaultPlan"] = "Free"
        });
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode); // Form shown again with the error.
        Assert.Contains("between 1 and 95 MB", await invalid.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ClosingSignUpsHidesRegistrationExceptForInvitations()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(useIdentity: true);
        await using (var scope = fixture.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SystemSettingsService>()
                .SaveAsync(false, 10, null, SubscriptionPlan.Free, 1);

        using var page = await fixture.SendAsync("/Account/Register", userId: null);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Sign-ups are closed", html);
        Assert.DoesNotContain("name=\"Password\"", html);
    }

    [Fact]
    public async Task PlansLimitProjectsAndMembersAndAdminsCanUpgrade()
    {
        await using var fixture = await CreateAsync();
        // Workspace 10 has no subscription row, so it is on Free: 3 active projects, 5 members (it has 4).
        for (var number = 1; number <= 3; number++)
            await fixture.PostAsync("/Project/Create", new() { ["Name"] = $"Extra {number}", ["WorkspaceId"] = "10", ["Template"] = "Basic" },
                AdminId, "/Project/Create");
        Assert.Equal(3, await WithDbAsync(fixture, db => db.Projects.CountAsync(project => project.WorkspaceId == 10 && !project.IsArchived)));

        using (var blocked = await fixture.PostAsync("/Project/Create",
                   new() { ["Name"] = "Over the limit", ["WorkspaceId"] = "10", ["Template"] = "Basic" }, AdminId, "/Project/Create"))
            Assert.Contains("The Free plan allows 3 active projects", await blocked.Content.ReadAsStringAsync());

        await fixture.PostAsync("/WorkSpace/InviteMember", new() { ["WorkspaceId"] = "10", ["Email"] = "first@example.invalid" }, AdminId, FormPage);
        await fixture.PostAsync("/WorkSpace/InviteMember", new() { ["WorkspaceId"] = "10", ["Email"] = "second@example.invalid" }, AdminId, FormPage);
        Assert.Equal(1, await WithDbAsync(fixture, db => db.WorkspaceInvitations.CountAsync(invitation => invitation.WorkspaceId == 10)));

        // Upgrade to Pro, record a payment, and the limits are lifted.
        using (var upgraded = await AdminPostAsync(fixture, "/Admin/UpdateSubscription/10",
                   new() { ["plan"] = "Pro", ["status"] = "Active", ["renewsAt"] = "2027-01-11", ["notes"] = "Paid by invoice" }))
            Assert.Equal("/Admin/Billing/10", upgraded.Headers.Location?.OriginalString);
        await AdminPostAsync(fixture, "/Admin/AddPayment/10",
            new() { ["amount"] = "29.00", ["description"] = "Pro plan, December", ["paidAt"] = DateTime.UtcNow.ToString("yyyy-MM-dd") });

        await fixture.PostAsync("/Project/Create", new() { ["Name"] = "After upgrade", ["WorkspaceId"] = "10", ["Template"] = "Basic" },
            AdminId, "/Project/Create");
        Assert.Equal(4, await WithDbAsync(fixture, db => db.Projects.CountAsync(project => project.WorkspaceId == 10 && !project.IsArchived)));

        using var billing = await fixture.SendAsync("/Admin/Billing/10", AdminId);
        var html = await billing.Content.ReadAsStringAsync();
        Assert.Contains("Pro plan, December", html);
        Assert.Contains("$29.00", html);

        // A cancelled subscription falls back to Free limits.
        await AdminPostAsync(fixture, "/Admin/UpdateSubscription/10", new() { ["plan"] = "Pro", ["status"] = "Cancelled" });
        using var cancelled = await fixture.PostAsync("/Project/Create",
            new() { ["Name"] = "While cancelled", ["WorkspaceId"] = "10", ["Template"] = "Basic" }, AdminId, "/Project/Create");
        Assert.Contains("The Free plan allows 3 active projects", await cancelled.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NewWorkspacesStartOnTheDefaultPlan()
    {
        await using var fixture = await CreateAsync();
        await AdminPostAsync(fixture, "/Admin/Settings", new()
        {
            ["AllowPublicRegistration"] = "true", ["MaxAttachmentSizeMb"] = "10", ["DefaultPlan"] = "Business"
        });

        using var created = await fixture.PostAsync("/WorkSpace/Create", new() { ["Name"] = "Brand new", ["Description"] = "" }, 1,
            "/WorkSpace", selectedWorkspaceId: 10);
        var plan = await WithDbAsync(fixture, db => db.WorkspaceSubscriptions
            .Where(item => item.WorkSpace.Name == "Brand new").Select(item => (SubscriptionPlan?)item.Plan).SingleOrDefaultAsync());
        Assert.Equal(SubscriptionPlan.Business, plan);
    }

    [Fact]
    public async Task ExportDownloadsAZipOfCsvFilesForEverythingOrOneWorkspace()
    {
        await using var fixture = await CreateAsync();

        using (var get = await fixture.SendAsync("/Admin/Download", AdminId))
            Assert.NotEqual(HttpStatusCode.OK, get.StatusCode); // POST only.

        using var everything = await AdminPostAsync(fixture, "/Admin/Download", new() { ["workspaceId"] = "" });
        Assert.Equal("application/zip", everything.Content.Headers.ContentType?.MediaType);
        using (var zip = new ZipArchive(await everything.Content.ReadAsStreamAsync()))
        {
            Assert.Contains(zip.Entries, entry => entry.Name == "users.csv");
            Assert.Contains(zip.Entries, entry => entry.Name == "tasks.csv");
            Assert.Contains(zip.Entries, entry => entry.Name == "billing.csv");
            var users = await new StreamReader(zip.GetEntry("users.csv")!.Open()).ReadToEndAsync();
            Assert.Contains("outside@example.invalid", users);
            Assert.DoesNotContain("PasswordHash", users);
        }

        using var one = await AdminPostAsync(fixture, "/Admin/Download", new() { ["workspaceId"] = "20" });
        using var scoped = new ZipArchive(await one.Content.ReadAsStreamAsync());
        var scopedUsers = await new StreamReader(scoped.GetEntry("users.csv")!.Open()).ReadToEndAsync();
        Assert.Contains("outside@example.invalid", scopedUsers);
        Assert.DoesNotContain("member@example.invalid", scopedUsers);

        using var forbidden = await fixture.PostAsync("/Admin/Download", new() { ["workspaceId"] = "" }, 2, "/Task/Details/1");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}
