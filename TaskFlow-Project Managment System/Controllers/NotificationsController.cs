using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Context;

namespace TaskFlow_Project_Managment_System.Controllers
{
    public class NotificationsController : Controller
    {
        private readonly WorkFlowContext _context;

        public NotificationsController(WorkFlowContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            int? selectedWorkspaceId = null;

            if (Request.Cookies.TryGetValue("SelectedWorkspaceId", out var savedWorkspaceId) &&
                int.TryParse(savedWorkspaceId, out var workspaceId))
            {
                selectedWorkspaceId = workspaceId;
            }

            var notifications = await _context.Notifications
                .AsNoTracking()
                .Where(notification =>
                    notification.UserId == 1 &&
                    notification.WorkspaceId == selectedWorkspaceId)
                .OrderByDescending(notification => notification.CreatedAt)
                .ToListAsync();

            return View(notifications);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAsRead(int id)
        {
            int? selectedWorkspaceId = null;

            if (Request.Cookies.TryGetValue("SelectedWorkspaceId", out var savedWorkspaceId) &&
                int.TryParse(savedWorkspaceId, out var workspaceId))
            {
                selectedWorkspaceId = workspaceId;
            }

            var notification = await _context.Notifications
                .FirstOrDefaultAsync(notification =>
                    notification.Id == id &&
                    notification.UserId == 1 &&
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