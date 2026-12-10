namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record WorkspaceSettingsViewModel(
    int WorkspaceId, string WorkspaceName, IReadOnlyList<WorkspaceMemberViewModel> Members);

public sealed record WorkspaceMemberViewModel(
    int Id, string Name, string? Email, string? Role, bool IsOwner, bool CanRemove, bool CanPromote)
{
    public bool CanDemote { get; init; }
}
