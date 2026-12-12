using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Http;

namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public class TaskFormViewModel
{
    public int? Id { get; set; }
    public string? ConcurrencyToken { get; set; }
    [Required(ErrorMessage = "Enter a task title."), StringLength(200, ErrorMessage = "Task title cannot exceed 200 characters.")] public string Title { get; set; } = "";
    [StringLength(4000, ErrorMessage = "Description cannot exceed 4,000 characters.")] public string? Description { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose a project.")] public int ProjectId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose a board column.")] public int BoardColumnId { get; set; }
    [Range(0, 3, ErrorMessage = "Choose a supported priority.")] public int Priority { get; set; }
    public DateTime? DueDate { get; set; }
    [Range(typeof(decimal), "0", "999999.99", ErrorMessage = "Estimated time must be from 0 to 999,999.99 hours.")] public decimal? EstimatedTime { get; set; }
    public List<int> AssigneeIds { get; set; } = [];
    public List<int> LabelIds { get; set; } = [];
    public IReadOnlyList<SelectListItem> Projects { get; set; } = [];
    public IReadOnlyList<SelectListItem> Columns { get; set; } = [];
    public IReadOnlyList<SelectListItem> Users { get; set; } = [];
    public IReadOnlyList<TaskLabelChoice> Labels { get; set; } = [];
    public IFormFile? Attachment { get; set; }
}

public sealed record TaskLabelChoice(int Id, string Name, string? Color);
