using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class WorkSpaceConfiguration : IEntityTypeConfiguration<WorkSpace>
    {
        public void Configure(EntityTypeBuilder<WorkSpace> builder)
        {
            builder.ToTable("Workspaces");
            builder.HasKey(workspace => workspace.Id);

            builder.Property(workspace => workspace.Name)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(workspace => workspace.Description)
                .HasMaxLength(500);

            builder.HasOne(workspace => workspace.Owner)
                .WithMany(user => user.OwnedWorkspaces)
                .HasForeignKey(workspace => workspace.OwnerId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
