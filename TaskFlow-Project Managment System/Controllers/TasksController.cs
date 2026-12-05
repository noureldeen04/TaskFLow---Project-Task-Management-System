using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[Authorize]
public class TasksController(TaskBL taskBL) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? projectId, int? assigneeId, int? priority,
        int? status, int? labelId, DateTime? dueBefore)
    {
        var data = await taskBL.GetListAsync(q, projectId, assigneeId, priority, status, labelId, dueBefore);
        ViewBag.Projects = data.Projects;
        ViewBag.Users = data.Users;
        ViewBag.Labels = data.Labels;
        ViewBag.Query = q;
        ViewBag.ProjectId = projectId;
        ViewBag.AssigneeId = assigneeId;
        ViewBag.Priority = priority;
        ViewBag.Status = status;
        ViewBag.LabelId = labelId;
        ViewBag.DueBefore = dueBefore;
        return View(data.Tasks);
    }

    [HttpGet]
    public async Task<IActionResult> Archived()
    {
        var data = await taskBL.GetListAsync(null, null, null, null, null, null, null, archived: true);
        ViewBag.Archived = true;
        ViewBag.Projects = data.Projects;
        ViewBag.Users = data.Users;
        ViewBag.Labels = data.Labels;
        return View("Index", data.Tasks);
    }
}
