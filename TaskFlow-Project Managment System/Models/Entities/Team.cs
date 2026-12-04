namespace TaskFlow_Project_Managment_System.Models.Entities
{
    public class Team
    {

        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }


        public int WorkspaceId { get; set; }
        public WorkSpace Workspace { get; set; } = null!;


        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;


        public ICollection<TeamMember> TeamMembers { get; set; }
            = new List<TeamMember>();

    }
}
