using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers
{
    [Authorize]
    public class NotificationsController : Controller
    {
        private readonly WorkFlowContext _context;
        private readonly WorkspaceAccessService _workspaceAccess;

        public NotificationsController(WorkFlowContext context, WorkspaceAccessService workspaceAccess)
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

            var selectedWorkspaceId = await _workspaceAccess.GetSelectedWorkspaceIdAsync();

            var notifications = await _context.Notifications
                .AsNoTracking()
                .Where(notification =>
                    notification.UserId == userId &&
                    notification.WorkspaceId == selectedWorkspaceId)
                .OrderByDescending(notification => notification.CreatedAt)
                .ToListAsync();

            return View(notifications);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAsRead(int id)
        {
            if (await _workspaceAccess.GetCurrentUserIdAsync() is not int userId)
            {
                return Challenge();
            }

            var selectedWorkspaceId = await _workspaceAccess.GetSelectedWorkspaceIdAsync();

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
    }
}
