using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class TimeEntryConfiguration : IEntityTypeConfiguration<TimeEntry>
    {
        // TimeEntry was configured in two blocks in WorkFlowContext. Both are kept,
        // in the same order: the second block overrides parts of the first
        // (constraint/index names, column types, and the User FK delete behavior).
        public void Configure(EntityTypeBuilder<TimeEntry> builder)
        {
            ConfigureBase(builder);
            ConfigureOverrides(builder);
        }

        private static void ConfigureBase(EntityTypeBuilder<TimeEntry> builder)
        {
            builder.ToTable("TimeEntries");

            builder.HasKey(entry => entry.Id);

            builder.Property(entry => entry.StartTime)
                .IsRequired();

            builder.Property(entry => entry.EndTime)
                .IsRequired(false);

            builder.Property(entry => entry.Description)
                .HasMaxLength(1000);

            builder.Property(entry => entry.IsManualEntry)
                .IsRequired()
                .HasDefaultValue(false);

            builder.HasOne(entry => entry.Task)
                .WithMany(task => task.TimeEntries)
                .HasForeignKey(entry => entry.TaskId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(entry => entry.User)
                .WithMany(user => user.TimeEntries)
                .HasForeignKey(entry => entry.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(entry => entry.TaskId);

            builder.HasIndex(entry => new
            {
                entry.UserId,
                entry.StartTime
            });

            // One active timer per user
            builder.HasIndex(entry => entry.UserId)
                .IsUnique()
                .HasFilter("[EndTime] IS NULL");
        }

        private static void ConfigureOverrides(EntityTypeBuilder<TimeEntry> builder)
        {
            builder.ToTable("TimeEntries", table =>
            {
                table.HasCheckConstraint(
                    "CK_TimeEntries_EndTime_After_StartTime",
                    "[EndTime] IS NULL OR [EndTime] > [StartTime]");
            });

            builder.HasKey(x => x.Id)
                .HasName("PK_TimeEntries");

            builder.Property(x => x.Id)
                .UseIdentityColumn();

            builder.Property(x => x.TaskId)
                .IsRequired();

            builder.Property(x => x.UserId)
                .IsRequired();

            builder.Property(x => x.StartTime)
                .HasColumnType("datetime2")
                .IsRequired();

            builder.Property(x => x.EndTime)
                .HasColumnType("datetime2")
                .IsRequired(false);

            builder.Property(x => x.Description)
                .HasMaxLength(1000)
                .IsRequired(false);

            builder.Property(x => x.IsManualEntry)
                .HasDefaultValue(false)
                .IsRequired();

            // Task relationship
            builder.HasOne(x => x.Task)
                .WithMany(x => x.TimeEntries)
                .HasForeignKey(x => x.TaskId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_TimeEntries_Tasks");

            // User relationship
            builder.HasOne(x => x.User)
                .WithMany(x => x.TimeEntries)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_TimeEntries_AspNetUsers");

            // Index 1
            builder.HasIndex(x => x.TaskId)
                .HasDatabaseName("IX_TimeEntries_TaskId");

            // Index 2
            builder.HasIndex(x => new { x.UserId, x.StartTime })
                .HasDatabaseName("IX_TimeEntries_UserId_StartTime");

            // Index 3: One active timer per user
            builder.HasIndex(x => x.UserId)
                .IsUnique()
                .HasFilter("[EndTime] IS NULL")
                .HasDatabaseName("IX_TimeEntries_UserId");
        }
    }
}
