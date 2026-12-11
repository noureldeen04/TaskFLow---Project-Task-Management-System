using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class ActivityLogConfiguration : IEntityTypeConfiguration<ActivityLog>
    {
        public void Configure(EntityTypeBuilder<ActivityLog> builder)
        {
            builder.ToTable("ActivityLogs");
            builder.HasKey(activity => activity.Id);

            builder.Property(activity => activity.ActorType)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(activity => activity.EntityType)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(activity => activity.ActionType)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(activity => activity.ActorName)
                .HasMaxLength(100);

            builder.Property(activity => activity.Description)
                .IsRequired()
                .HasMaxLength(1000);

            builder.Property(activity => activity.OldValues);
            builder.Property(activity => activity.NewValues);

            builder.Property(activity => activity.CreatedAt)
                .IsRequired();

            builder.HasOne(activity => activity.Workspace)
                .WithMany(workspace => workspace.ActivityLogs)
                .HasForeignKey(activity => activity.WorkspaceId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            builder.HasOne(activity => activity.User)
                .WithMany(user => user.ActivityLogs)
                .HasForeignKey(activity => activity.UserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            builder.HasIndex(activity => new
            {
                activity.WorkspaceId,
                activity.CreatedAt
            });

            builder.HasIndex(activity => new
            {
                activity.UserId,
                activity.CreatedAt
            });

            builder.HasIndex(activity => new
            {
                activity.EntityType,
                activity.EntityId
            });

            builder.HasIndex(activity => new
            {
                activity.ActionType,
                activity.CreatedAt
            });
        }
    }
}
