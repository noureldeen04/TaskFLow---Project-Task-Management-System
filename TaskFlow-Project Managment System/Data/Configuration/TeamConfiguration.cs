using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TeamConfiguration : IEntityTypeConfiguration<Team>
    {
        public void Configure(EntityTypeBuilder<Team> builder)
        {
            builder.ToTable("Teams");
            builder.HasKey(team => team.Id);

            builder.Property(team => team.Name)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(team => team.Description)
                .HasMaxLength(500);

            builder.Property(team => team.CreatedAt)
                .IsRequired();

            builder.HasOne(team => team.Workspace)
                .WithMany(workspace => workspace.Teams)
                .HasForeignKey(team => team.WorkspaceId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(team => new
            {
                team.WorkspaceId,
                team.Name
            }).IsUnique();
        }
    }
}
