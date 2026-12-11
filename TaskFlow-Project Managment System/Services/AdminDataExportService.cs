using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>
/// Admin data export: a ZIP of CSV files for the whole platform or one workspace. Password hashes, security stamps,
/// tokens and attachment file contents are never exported.
/// </summary>
public sealed class AdminDataExportService(WorkFlowContext db)
{
    public async Task<byte[]> CreateZipAsync(int? workspaceId, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var workspaces = db.WorkSpaces.AsNoTracking().Where(item => workspaceId == null || item.Id == workspaceId);
            var projects = db.Projects.AsNoTracking().Where(item => workspaceId == null || item.WorkspaceId == workspaceId);
            var tasks = db.Tasks.AsNoTracking().Where(item => workspaceId == null || item.projects.WorkspaceId == workspaceId);
            var ownerIds = workspaces.Select(item => item.OwnerId);
            var users = db.Users.AsNoTracking().Where(user => workspaceId == null || user.WorkspaceId == workspaceId || ownerIds.Contains(user.Id));

            var roleNames = await (from link in db.UserRoles
                                   join role in db.Roles on link.RoleId equals role.Id
                                   select new { link.UserId, role.Name }).ToListAsync(cancellationToken);
            var rolesByUser = roleNames.GroupBy(item => item.UserId)
                .ToDictionary(group => group.Key, group => string.Join(";", group.Select(item => item.Name).Order()));

            await WriteAsync(zip, "users.csv", ["Id", "FullName", "Email", "EmailConfirmed", "Roles", "WorkspaceId", "LockedUntil"],
                (await users.OrderBy(user => user.Id).ToListAsync(cancellationToken)).Select(user => new object?[]
                {
                    user.Id, user.FullName, user.Email, user.EmailConfirmed, rolesByUser.GetValueOrDefault(user.Id), user.WorkspaceId,
                    user.LockoutEnd > DateTimeOffset.UtcNow ? user.LockoutEnd : null
                }));
            await WriteAsync(zip, "workspaces.csv", ["Id", "Name", "Description", "OwnerId", "CreatedAt"],
                (await workspaces.OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.Name, item.Description, item.OwnerId, item.CreatedAt }));
            await WriteAsync(zip, "subscriptions.csv", ["WorkspaceId", "Plan", "Status", "StartedAt", "RenewsAt", "Notes"],
                (await db.WorkspaceSubscriptions.AsNoTracking().Where(item => workspaceId == null || item.WorkspaceId == workspaceId)
                    .OrderBy(item => item.WorkspaceId).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.WorkspaceId, item.Plan, item.Status, item.StartedAt, item.RenewsAt, item.Notes }));
            await WriteAsync(zip, "billing.csv", ["Id", "WorkspaceId", "Amount", "Currency", "Description", "PaidAt", "RecordedByUserId"],
                (await db.BillingRecords.AsNoTracking().Where(item => workspaceId == null || item.WorkspaceId == workspaceId)
                    .OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.WorkspaceId, item.Amount, item.Currency, item.Description, item.PaidAt, item.RecordedByUserId }));
            await WriteAsync(zip, "teams.csv", ["Id", "WorkspaceId", "Name", "Description", "Members", "CreatedAt"],
                (await db.Teams.AsNoTracking().Where(item => workspaceId == null || item.WorkspaceId == workspaceId)
                    .OrderBy(item => item.Id)
                    .Select(item => new { item.Id, item.WorkspaceId, item.Name, item.Description, Members = item.TeamMembers.Count, item.CreatedAt })
                    .ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.WorkspaceId, item.Name, item.Description, item.Members, item.CreatedAt }));
            await WriteAsync(zip, "projects.csv", ["Id", "WorkspaceId", "Name", "Description", "Template", "IsArchived", "CreatedAt"],
                (await projects.OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.WorkspaceId, item.Name, item.Description, item.Template, item.IsArchived, item.CreatedAt }));
            await WriteAsync(zip, "tasks.csv", ["Id", "ProjectId", "Title", "Status", "Priority", "DueDate", "EstimatedHours", "IsArchived", "Assignees"],
                (await tasks.OrderBy(item => item.Id)
                    .Select(item => new
                    {
                        item.Id, item.ProjectId, item.Title, item.BoardColumn.Status, item.Priority, item.DueDate, item.EstimatedTime, item.IsArchived,
                        Assignees = item.TaskAssignees.Select(link => link.UserId).ToList()
                    })
                    .ToListAsync(cancellationToken))
                .Select(item => new object?[]
                {
                    item.Id, item.ProjectId, item.Title, item.Status, item.Priority, item.DueDate, item.EstimatedTime, item.IsArchived,
                    string.Join(";", item.Assignees)
                }));
            await WriteAsync(zip, "time-entries.csv", ["Id", "TaskId", "UserId", "StartTime", "EndTime", "Hours", "IsManualEntry", "Description"],
                (await db.TimeEntries.AsNoTracking().Where(item => tasks.Any(task => task.Id == item.TaskId))
                    .OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[]
                {
                    item.Id, item.TaskId, item.UserId, item.StartTime, item.EndTime,
                    item.EndTime is null ? null : Math.Round((item.EndTime.Value - item.StartTime).TotalHours, 2),
                    item.IsManualEntry, item.Description
                }));
            await WriteAsync(zip, "comments.csv", ["Id", "TaskId", "UserId", "Content", "CreatedAt"],
                (await db.Comments.AsNoTracking().Where(item => tasks.Any(task => task.Id == item.TaskId))
                    .OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.TaskId, item.UserId, item.Content, item.CreatedAt }));
            await WriteAsync(zip, "attachments.csv", ["Id", "TaskId", "UploadedByUserId", "FileName", "ContentType", "FileSize", "UploadedAt"],
                (await db.Attachments.AsNoTracking().Where(item => tasks.Any(task => task.Id == item.TaskId))
                    .OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[] { item.Id, item.TaskId, item.UploadedByUserId, item.FileName, item.ContentType, item.FileSize, item.UploadedAt }));
            await WriteAsync(zip, "activity.csv", ["Id", "WorkspaceId", "UserId", "ActorName", "EntityType", "EntityId", "Action", "Description", "CreatedAt"],
                (await db.ActivityLogs.AsNoTracking().Where(item => workspaceId == null || item.WorkspaceId == workspaceId)
                    .OrderBy(item => item.Id).ToListAsync(cancellationToken))
                .Select(item => new object?[]
                {
                    item.Id, item.WorkspaceId, item.UserId, item.ActorName, item.EntityType, item.EntityId, item.ActionType, item.Description, item.CreatedAt
                }));
        }

        return buffer.ToArray();
    }

    private static async Task WriteAsync(ZipArchive zip, string name, string[] header, IEnumerable<object?[]> rows)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteLineAsync(string.Join(",", header.Select(Escape)));
        foreach (var row in rows)
            await writer.WriteLineAsync(string.Join(",", row.Select(value => Escape(Format(value)))));
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime date => DateTime.SpecifyKind(date, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    // Same rules as the activity-log export: quote every cell and stop spreadsheet formulas from running.
    internal static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        var firstContent = 0;
        while (firstContent < text.Length &&
               (char.IsWhiteSpace(text[firstContent]) || char.IsControl(text[firstContent]) ||
                char.GetUnicodeCategory(text[firstContent]) == UnicodeCategory.Format))
            firstContent++;

        if ((firstContent < text.Length &&
             text[firstContent] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠') ||
            text.AsSpan(0, firstContent).IndexOfAny('\t', '\r', '\n') >= 0)
            text = "'" + text;

        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
