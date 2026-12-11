using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class SystemSettingsConfiguration : IEntityTypeConfiguration<SystemSettings>
    {
        public void Configure(EntityTypeBuilder<SystemSettings> builder)
        {
            builder.ToTable("SystemSettings", table =>
            {
                table.HasCheckConstraint("CK_SystemSettings_Singleton", "[Id] = 1");
                table.HasCheckConstraint("CK_SystemSettings_MaxAttachmentSizeMb", "[MaxAttachmentSizeMb] BETWEEN 1 AND 95");
            });
            builder.HasKey(settings => settings.Id);
            builder.Property(settings => settings.Id).ValueGeneratedNever();
            builder.Property(settings => settings.MaintenanceMessage).HasMaxLength(500);
            builder.Property(settings => settings.DefaultPlan).HasConversion<int>();
            builder.HasData(new SystemSettings
            {
                Id = SystemSettings.SingletonId,
                AllowPublicRegistration = true,
                MaxAttachmentSizeMb = 10,
                DefaultPlan = SubscriptionPlan.Free,
                UpdatedAt = new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc)
            });
        }
    }

    public class WorkspaceSubscriptionConfiguration : IEntityTypeConfiguration<WorkspaceSubscription>
    {
        public void Configure(EntityTypeBuilder<WorkspaceSubscription> builder)
        {
            builder.ToTable("WorkspaceSubscriptions");
            builder.HasKey(subscription => subscription.Id);
            builder.Property(subscription => subscription.Plan).HasConversion<int>();
            builder.Property(subscription => subscription.Status).HasConversion<int>();
            builder.Property(subscription => subscription.Notes).HasMaxLength(1000);
            builder.HasIndex(subscription => subscription.WorkspaceId).IsUnique();
            builder.HasOne(subscription => subscription.WorkSpace)
                .WithOne()
                .HasForeignKey<WorkspaceSubscription>(subscription => subscription.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }

    public class BillingRecordConfiguration : IEntityTypeConfiguration<BillingRecord>
    {
        public void Configure(EntityTypeBuilder<BillingRecord> builder)
        {
            builder.ToTable("BillingRecords", table =>
                table.HasCheckConstraint("CK_BillingRecords_Amount", "[Amount] >= 0"));
            builder.HasKey(record => record.Id);
            builder.Property(record => record.Amount).HasPrecision(10, 2);
            builder.Property(record => record.Currency).HasMaxLength(3).IsRequired();
            builder.Property(record => record.Description).HasMaxLength(200).IsRequired();
            builder.HasIndex(record => new { record.WorkspaceId, record.PaidAt });
            builder.HasOne(record => record.WorkSpace)
                .WithMany()
                .HasForeignKey(record => record.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(record => record.RecordedByUser)
                .WithMany()
                .HasForeignKey(record => record.RecordedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
