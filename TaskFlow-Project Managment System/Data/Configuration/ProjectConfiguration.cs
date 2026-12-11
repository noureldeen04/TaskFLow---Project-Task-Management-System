using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class ProjectConfiguration : IEntityTypeConfiguration<Project>
    {
        public void Configure(EntityTypeBuilder<Project> builder)
        {
            builder.ToTable("Projects");
            builder.HasKey(project => project.Id);

            builder.Property(project => project.Name)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(project => project.Description)
                .HasMaxLength(1000);

            builder.HasOne(project => project.workSpaces)
                .WithMany(workspace => workspace.Projects)
                .HasForeignKey(project => project.WorkspaceId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(project => project.Users)
                .WithMany(user => user.CreatedProjects)
                .HasForeignKey(project => project.CreatedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(project => project.PermissionSettings)
                .WithOne(settings => settings.Project)
                .HasForeignKey<ProjectPermissionSettings>(
                    settings => settings.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Property(project => project.IsArchived)
                .IsRequired()
                .HasDefaultValue(false);

            builder.Property(project => project.ArchivedAt)
                .IsRequired(false);

            builder.HasOne<User>()
                .WithMany()
                .HasForeignKey(project => project.ArchivedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(project => project.IsArchived);
            builder.HasIndex(project => project.ArchivedByUserId);
        }
    }
}
