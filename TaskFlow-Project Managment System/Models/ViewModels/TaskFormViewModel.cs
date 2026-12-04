using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public class TaskFormViewModel
{
    public int? Id { get; set; }
    [Required, StringLength(200)] public string Title { get; set; } = "";
    [StringLength(4000)] public string? Description { get; set; }
    [Range(1, int.MaxValue)] public int ProjectId { get; set; }
    [Range(1, int.MaxValue)] public int BoardColumnId { get; set; }
    [Range(0, 3, ErrorMessage = "Choose a supported priority.")] public int Priority { get; set; }
    public DateTime? DueDate { get; set; }
    [Range(typeof(decimal), "0", "999999.99", ErrorMessage = "Estimated time must be zero or greater.")] public decimal? EstimatedTime { get; set; }
    public List<int> AssigneeIds { get; set; } = [];
    public List<int> LabelIds { get; set; } = [];
    public IReadOnlyList<SelectListItem> Projects { get; set; } = [];
    public IReadOnlyList<SelectListItem> Columns { get; set; } = [];
    public IReadOnlyList<SelectListItem> Users { get; set; } = [];
    public IReadOnlyList<SelectListItem> Labels { get; set; } = [];
}
