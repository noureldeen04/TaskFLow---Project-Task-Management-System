using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class DueDateReminderBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DueDateReminderBackgroundService> _logger;

    public DueDateReminderBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<DueDateReminderBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Due Date Reminder Background Service started.");

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));

        try
        {
            do
            {
                try
                {
                    await CheckDueDateRemindersAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "An error occurred while checking due date reminders.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Due Date Reminder Background Service stopped.");
        }
    }

    private TimeZoneInfo GetCairoTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
        }
    }

    private async Task CheckDueDateRemindersAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var context = scope.ServiceProvider
            .GetRequiredService<WorkFlowContext>();

        var notificationService = scope.ServiceProvider
            .GetRequiredService<NotificationService>();

        var emailSender = scope.ServiceProvider
            .GetRequiredService<IAccountEmailSender>();

        var cairoTimeZone = GetCairoTimeZone();

        var cairoNow = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.UtcNow,
            cairoTimeZone);

        var nowLocal = DateTime.SpecifyKind(
            cairoNow,
            DateTimeKind.Unspecified);

        var reminderWindow = TimeSpan.FromHours(24);
        var reminderEnd = nowLocal.Add(reminderWindow);

        var tasks = await context.Tasks
            .Include(t => t.TaskAssignees)
                .ThenInclude(a => a.User)
            .Include(t => t.projects)
            .Where(t =>
                !t.IsArchived &&
                t.BoardColumn.Status != TaskFlow_Project_Managment_System.Models.Enums.TaskStatus.Taskstatus.Done &&
                t.DueDate.HasValue &&
                t.DueDate.Value > nowLocal &&
                t.DueDate.Value <= reminderEnd)
            .ToListAsync(cancellationToken);

        _logger.LogInformation(
            "Found {TaskCount} tasks due within the next 24 hours.",
            tasks.Count);

        foreach (var task in tasks)
        {
            var dueDate = task.DueDate!.Value;

            var relatedUrl = $"/Task/Details/{task.Id}";

            var message =
                $"This task is due on {dueDate:yyyy-MM-dd HH:mm} (Cairo time).";

            foreach (var assignee in task.TaskAssignees)
            {
                var user = assignee.User;

                if (user == null)
                    continue;

                var alreadyNotified = await context.Notifications
                    .AnyAsync(n =>
                        n.UserId == user.Id &&
                        n.Type == "TaskDueSoon" &&
                        n.RelatedUrl == relatedUrl &&
                        n.Message == message,
                        cancellationToken);

                if (alreadyNotified)
                    continue;

                if (user.EmailConfirmed &&
                    !string.IsNullOrWhiteSpace(user.Email))
                {
                    try
                    {
                        var subject = $"Task due soon: {task.Title}";

                        var htmlBody = $"""
                    <h2>Task Due Soon</h2>
                    <p>Your assigned task <strong>{System.Net.WebUtility.HtmlEncode(task.Title)}</strong> is due within the next 24 hours.</p>
                    <p>Due date: {dueDate:dd MMM yyyy, hh:mm tt} (Cairo time)</p>
                    """;

                        await emailSender.SendAsync(
                            user.Email,
                            subject,
                            htmlBody,
                            cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "Failed to send due date reminder email to user {UserId} for task {TaskId}.",
                            user.Id,
                            task.Id);
                    }
                }

                var notification = notificationService.Create(
                    user.Id,
                    task.projects.WorkspaceId,
                    $"Task due soon: {task.Title}",
                    message,
                    "TaskDueSoon",
                    relatedUrl);

                await context.SaveChangesAsync(cancellationToken);

                await notificationService.SendToUserAsync(notification);
            }
        }
    }
}