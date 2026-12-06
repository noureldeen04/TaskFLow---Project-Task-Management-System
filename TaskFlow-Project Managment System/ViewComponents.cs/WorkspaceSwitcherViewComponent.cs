using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Models.ViewModels;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.ViewComponents
{
    public class WorkspaceSwitcherViewComponent(WorkspaceAccessService workspaceAccess) : ViewComponent
    {
        public async Task<IViewComponentResult> InvokeAsync()
        {
            var workspaces = await workspaceAccess.QueryAccessibleWorkspacesAsync();
            var model = new WorkspaceSwitcherViewModel
            {
                Workspaces = await workspaces.AsNoTracking().OrderBy(workspace => workspace.Name).ToListAsync(),
                SelectedWorkspaceId = await workspaceAccess.GetSelectedWorkspaceIdAsync()
            };

            return View(model);
        }
    }
}
