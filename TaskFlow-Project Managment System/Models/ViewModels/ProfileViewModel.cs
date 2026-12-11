namespace TaskFlow_Project_Managment_System.Models.ViewModels;

public sealed record ProfileViewModel(
    string FullName,
    string Email,
    bool EmailConfirmed,
    string UserName,
    string? PhoneNumber,
    IReadOnlyList<string> Roles,
    string? MembershipWorkspace,
    IReadOnlyList<string> OwnedWorkspaces,
    int OpenAssignedTasks,
    int CompletedAssignedTasks,
    decimal HoursTracked,
    int Comments,
    bool CanDeleteAccount);
