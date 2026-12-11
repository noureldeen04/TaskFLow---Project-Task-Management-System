using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class NotificationDigestBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationDigestBackgroundService> _logger;
    private DateOnly? _lastDailyDigestDate;

    public NotificationDigestBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<NotificationDigestBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Notification Digest Background Service started.");

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));

        try
        {
            do
            {
                try
                {
                    await SendDailyDigestIfDueAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "An error occurred while sending notification digests.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Notification Digest Background Service stopped.");
        }
    }

    private static TimeZoneInfo GetCairoTimeZone()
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

    private async Task SendDailyDigestIfDueAsync(CancellationToken cancellationToken)
    {
        var cairoTimeZone = GetCairoTimeZone();
        var cairoNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, cairoTimeZone);
        var today = DateOnly.FromDateTime(cairoNow);

        // Send once per day around 08:00 AM Cairo time.
        if (cairoNow.Hour < 8 || _lastDailyDigestDate == today)
            return;

        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IAccountEmailSender>();

        var sinceUtc = DateTime.UtcNow.AddHours(-24);

        var notifications = await context.Notifications
            .AsNoTracking()
            .Where(n => !n.IsRead && n.CreatedAt >= sinceUtc)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new
            {
                n.UserId,
                n.Title,
                n.Message,
                n.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var userIds = notifications.Select(n => n.UserId).Distinct().ToList();
        if (userIds.Count == 0)
        {
            _lastDailyDigestDate = today;
            return;
        }

        var users = await context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id) && u.EmailConfirmed && u.Email != null)
            .Select(u => new { u.Id, u.Email, u.FullName })
            .ToListAsync(cancellationToken);

        foreach (var user in users)
        {
            var userNotifications = notifications
                .Where(n => n.UserId == user.Id)
                .Take(20)
                .ToList();

            if (userNotifications.Count == 0 || string.IsNullOrWhiteSpace(user.Email))
                continue;

            var itemsHtml = string.Join("", userNotifications.Select(n =>
                $"<li><strong>{System.Net.WebUtility.HtmlEncode(n.Title)}</strong><br/>{System.Net.WebUtility.HtmlEncode(n.Message)}</li>"));

            var subject = "TaskFlow daily digest";
            var htmlBody = $"""
                <h2>Your daily TaskFlow digest</h2>
                <p>Hi {System.Net.WebUtility.HtmlEncode(user.FullName)}, here are your unread updates from the last 24 hours:</p>
                <ul>{itemsHtml}</ul>
                """;

            try
            {
                await emailSender.SendAsync(user.Email!, subject, htmlBody, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send daily digest email to user {UserId}.", user.Id);
            }
        }

        _lastDailyDigestDate = today;
        _logger.LogInformation("Daily notification digest completed for {UserCount} users.", users.Count);
    }
}