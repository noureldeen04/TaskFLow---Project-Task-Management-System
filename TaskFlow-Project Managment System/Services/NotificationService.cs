
using Microsoft.AspNetCore.SignalR;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Hubs;

namespace TaskFlow_Project_Managment_System.Services
{
    public class NotificationService
    {
        private readonly WorkFlowContext _context;
        private readonly IHubContext<NotificationHub> _hubContext;
        private readonly ILogger<NotificationService> _logger;

        public NotificationService(
            WorkFlowContext context,
            IHubContext<NotificationHub> hubContext,
            ILogger<NotificationService> logger)
        {
            _context = context;
            _hubContext = hubContext;
            _logger = logger;
        }

        public Notification Create(
            int userId,
            int? workspaceId,
            string title,
            string message,
            string type,
            string? relatedUrl = null)
        {
            var notification = new Notification
            {
                UserId = userId,
                WorkspaceId = workspaceId,
                Title = title,
                Message = message,
                Type = type,
                RelatedUrl = relatedUrl,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.Notifications.Add(notification);

            return notification;
        }

        public async Task SendToUserAsync(Notification notification)
        {
            try
            {
                await _hubContext.Clients
                    .User(notification.UserId.ToString())
                    .SendAsync("ReceiveNotification", new
                    {
                        id = notification.Id,
                        title = notification.Title,
                        message = notification.Message,
                        type = notification.Type,
                        relatedUrl = notification.RelatedUrl,
                        createdAt = notification.CreatedAt,
                        unread = true
                    });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to send notification {NotificationId} to user {UserId}.",
                    notification.Id,
                    notification.UserId);
            }
        }
    }
}
