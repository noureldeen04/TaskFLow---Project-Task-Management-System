using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public sealed class TaskPickerTests
{
    [Fact]
    public async Task CreateAndEditRoundTripMultipleSelectionsAndSavedColors()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        await fixture.AssignRoleAsync(2, SystemRoles.Admin);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        db.Labels.AddRange(new Label { Id = 41, ProjectId = 10, Name = "Review", Color = "#002244" },
            new Label { Id = 42, ProjectId = 10, Name = "Urgent", Color = "#ffdd00" });
        await db.SaveChangesAsync();

        using var create = await fixture.SendAsync("/Task/Create?projectId=10");
        var createHtml = await create.Content.ReadAsStringAsync();
        Assert.Contains("data-task-picker=\"labels\"", createHtml);
        Assert.DoesNotContain("name=\"AssigneeIds\"", createHtml);
        var created = await fixture.PostAsync("/Task/Create", new()
        {
            ["ProjectId"] = "10", ["BoardColumnId"] = "10", ["Title"] = "Picker test",
            ["LabelIds[0]"] = "41", ["LabelIds[1]"] = "42"
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var id = created.Headers.Location!.OriginalString.Split('/').Last();
        var path = "/Task/Edit/" + id;
        async Task<string> EditPage()
        {
            using var page = await fixture.SendAsync(path);
            page.EnsureSuccessStatusCode();
            return await page.Content.ReadAsStringAsync();
        }
        var html = await EditPage();
        Assert.Contains("data-task-picker=\"members\"", html);
        Assert.Matches("<option(?=[^>]*value=\"41\")(?=[^>]*data-color=\"#002244\")(?=[^>]*selected)[^>]*>Review", html);
        Assert.Matches("<option(?=[^>]*value=\"42\")(?=[^>]*selected)[^>]*>Urgent", html);
        using var edit = await fixture.PostAsync(path, new()
        {
            ["Id"] = id, ["ProjectId"] = "10", ["BoardColumnId"] = "10", ["Title"] = "Picker test",
            ["ConcurrencyToken"] = WebUtility.HtmlDecode(Regex.Match(html, "name=\"ConcurrencyToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value),
            ["AssigneeIds[0]"] = "2", ["AssigneeIds[1]"] = "5", ["LabelIds"] = "42"
        }, formPage: path);
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        html = await EditPage();
        Assert.Matches("<option(?=[^>]*value=\"2\")(?=[^>]*selected)[^>]*>Task Member", html);
        Assert.Matches("<option(?=[^>]*value=\"5\")(?=[^>]*selected)[^>]*>Second Member", html);
        Assert.DoesNotMatch("<option(?=[^>]*value=\"41\")(?=[^>]*selected)", html);
        Assert.Matches("<option(?=[^>]*data-color=\"#ffdd00\")(?=[^>]*selected)", html);
    }
}
