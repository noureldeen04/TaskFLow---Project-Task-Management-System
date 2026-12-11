
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class NotificationsController : Controller
    {
        private readonly WorkFlowContext _context;
        private readonly WorkspaceAccessService _workspaceAccess;

        public NotificationsController(
            WorkFlowContext context,
            WorkspaceAccessService workspaceAccess)
        {
            _context = context;
            _workspaceAccess = workspaceAccess;
        }

        public async Task<IActionResult> Index()
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is not int userId)
            {
                return Challenge();
            }

            var selectedWorkspaceId =
                await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var notifications = await _context.Notifications
                .AsNoTracking()
                .Where(notification =>
                    notification.UserId == userId &&
                    notification.WorkspaceId == selectedWorkspaceId)
                .OrderByDescending(notification => notification.CreatedAt)
                .ToListAsync();

            return View(notifications);
        }

        [HttpGet]
        public async Task<IActionResult> Open(int id)
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is not int userId)
            {
                return Challenge();
            }

            var selectedWorkspaceId =
                await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var notification = await _context.Notifications
                .FirstOrDefaultAsync(notification =>
                    notification.Id == id &&
                    notification.UserId == userId &&
                    notification.WorkspaceId == selectedWorkspaceId);

            if (notification == null)
            {
                return NotFound();
            }

            if (!notification.IsRead)
            {
                notification.IsRead = true;
                await _context.SaveChangesAsync();
            }

            if (!string.IsNullOrWhiteSpace(notification.RelatedUrl) &&
                Url.IsLocalUrl(notification.RelatedUrl))
            {
                return LocalRedirect(notification.RelatedUrl);
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAsRead(int id)
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is not int userId)
            {
                return Challenge();
            }

            var selectedWorkspaceId =
                await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var notification = await _context.Notifications
                .FirstOrDefaultAsync(notification =>
                    notification.Id == id &&
                    notification.UserId == userId &&
                    notification.WorkspaceId == selectedWorkspaceId);

            if (notification == null)
            {
                return NotFound();
            }

            notification.IsRead = true;
            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAllAsRead()
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is not int userId)
            {
                return Challenge();
            }

            var selectedWorkspaceId =
                await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var unread = await _context.Notifications
                .Where(notification =>
                    notification.UserId == userId &&
                    notification.WorkspaceId == selectedWorkspaceId &&
                    !notification.IsRead)
                .ToListAsync();

            if (unread.Count > 0)
            {
                foreach (var notification in unread)
                    notification.IsRead = true;

                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
