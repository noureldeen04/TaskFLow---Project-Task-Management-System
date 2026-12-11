using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
    {
        public void Configure(EntityTypeBuilder<Notification> builder)
        {
            builder.ToTable("Notifications");
            builder.HasKey(notification => notification.Id);

            builder.Property(notification => notification.Title)
                .IsRequired()
                .HasMaxLength(150);

            builder.Property(notification => notification.Message)
                .IsRequired()
                .HasMaxLength(1000);

            builder.Property(notification => notification.Type)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(notification => notification.RelatedUrl)
                .HasMaxLength(500);

            builder.Property(notification => notification.IsRead)
                .IsRequired();

            builder.Property(notification => notification.CreatedAt)
                .IsRequired();

            builder.HasOne(notification => notification.User)
                .WithMany()
                .HasForeignKey(notification => notification.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(notification => notification.WorkSpace)
                .WithMany()
                .HasForeignKey(notification => notification.WorkspaceId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        }
    }
}
