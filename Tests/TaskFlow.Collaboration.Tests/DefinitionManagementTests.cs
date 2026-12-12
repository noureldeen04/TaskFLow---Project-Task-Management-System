using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class DefinitionManagementTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ConfirmedDeletionRemovesOnlyTheSelectedDefinitionsAndReferences(int user)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        if (user == 3) await fixture.AssignRoleAsync(user, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        const string form = "/WorkSpace/Details/10";
        var values = new Dictionary<string, string>
        {
            ["projectId"] = "10", ["name"] = "Review", ["color"] = "#123456", ["type"] = "0"
        };
        foreach (var kind in new[] { "Label", "CustomField" })
        {
            using var create = await fixture.PostAsync("/Kanban/Create" + kind, values, user, form, 10);
            Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        }

        var label = await db.Labels.SingleAsync();
        var field = await db.CustomFields.SingleAsync();
        db.TaskLabels.Add(new TaskLabel { TaskId = 1, LabelId = label.Id });
        db.TaskCustomFieldValues.Add(new TaskCustomFieldValue { TaskId = 1, CustomFieldId = field.Id, Value = "keep until confirmed" });
        db.Labels.Add(new Label { ProjectId = 20, Name = "Other" });
        db.CustomFields.Add(new CustomField { ProjectId = 20, Name = "Other" });
        await db.SaveChangesAsync();

        foreach (var (kind, id, otherId) in new[] {
            ("Label", label.Id, await db.Labels.Where(x => x.ProjectId == 20).Select(x => x.Id).SingleAsync()),
            ("CustomField", field.Id, await db.CustomFields.Where(x => x.ProjectId == 20).Select(x => x.Id).SingleAsync())
        })
        {
            var path = "/Kanban/Delete" + kind;
            Dictionary<string, string> Fields(int target, int project, bool confirmed) => new()
            {
                ["id"] = target.ToString(), ["projectId"] = project.ToString(), ["confirmed"] = confirmed.ToString()
            };
            using var noToken = await fixture.SendAsync(path, user, new FormUrlEncodedContent(Fields(id, 10, true)),
                await fixture.IssueWorkspaceCookieAsync(10, user));
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
            using var unconfirmed = await fixture.PostAsync(path, Fields(id, 10, false), user, form, 10);
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            foreach (var (target, project) in new[] { (otherId, 10), (otherId, 20), (-1, 10) })
            {
                using var invalid = await fixture.PostAsync(path, Fields(target, project, true), user, form, 10);
                Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
            }
            using var deleted = await fixture.PostAsync(path, Fields(id, 10, true), user, form, 10);
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }
        Assert.False(await db.TaskLabels.AnyAsync());
        Assert.False(await db.TaskCustomFieldValues.AnyAsync());
        Assert.Equal(20, (await db.Labels.SingleAsync()).ProjectId);
        Assert.Equal(20, (await db.CustomFields.SingleAsync()).ProjectId);
        Assert.Equal(3, await db.Tasks.CountAsync());
    }

    [Fact]
    public async Task TaskPagesRenderSavedAndFallbackBadgesAndKeepSidebarNavigation()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        foreach (var (name, color) in new[] { ("Light", "#EEFFEE"), ("Dark", "#111122"), ("Invalid", "invalid"), ("Missing", "") })
        {
            db.TaskLabels.Add(new TaskLabel { TaskId = 1, labels = new Label { ProjectId = 10, Name = name, Color = color } });
        }
        await db.SaveChangesAsync();
        using var tasks = await fixture.SendAsync("/Tasks");
        var html = await tasks.Content.ReadAsStringAsync();
        var sidebar = Regex.Match(html, @"<aside\b[\s\S]*?</aside>").Value;
        Assert.Matches(@"<aside[^>]*>\s*<div class=""tf-sidebar-brand"">\s*<div class=""tf-brand-link"">", sidebar);
        var brand = sidebar[..sidebar.IndexOf("<button", StringComparison.Ordinal)];
        Assert.Contains("tf-brand-mark", brand);
        Assert.Contains("tf-brand-name", brand);
        Assert.DoesNotContain("href=", brand);
        foreach (var route in new[] { "Dashboard", "Project", "Kanban", "Gantt", "TimeTracking", "ActivityLog" })
            Assert.Contains("href=\"/" + route, sidebar);
        Assert.Contains("action=\"/WorkSpace/MyWorkspace", sidebar);
        var myTasks = Regex.Match(sidebar, @"<a\s+[^>]*title=""My tasks""[^>]*>").Value;
        var href = WebUtility.HtmlDecode(Regex.Match(myTasks, "href=\"([^\"]+)\"").Groups[1].Value);
        Assert.StartsWith("/Tasks", href);
        var labelId = await db.Labels.Where(x => x.Name == "Light").Select(x => x.Id).SingleAsync();
        foreach (var path in new[] { "/Tasks", href, "/Tasks?labelId=" + labelId, "/Kanban?projectId=10", "/Task/Details/1" })
        {
            using var response = await fixture.SendAsync(path);
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadAsStringAsync();
            Assert.Contains("background-color:#EEFFEE;color:#000\">Light</span>", page);
            Assert.Contains("background-color:#111122;color:#fff\">Dark</span>", page);
            Assert.Contains("background-color:#64748b;color:#fff\">Invalid</span>", page);
            Assert.Contains("background-color:#64748b;color:#fff\">Missing</span>", page);
        }
    }
}
