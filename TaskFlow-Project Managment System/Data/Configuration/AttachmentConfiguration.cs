using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
    {
        public void Configure(EntityTypeBuilder<Attachment> builder)
        {
            builder.ToTable("Attachments");
            builder.HasKey(attachment => attachment.Id);

            builder.Property(attachment => attachment.FileName)
                .IsRequired()
                .HasMaxLength(255);

            builder.Property(attachment => attachment.StoredFileName)
                .IsRequired()
                .HasMaxLength(255);

            builder.Property(attachment => attachment.StorageKey)
                .IsRequired()
                .HasMaxLength(1000);

            builder.Property(attachment => attachment.ContentType)
                .IsRequired()
                .HasMaxLength(150);

            builder.Property(attachment => attachment.FileSize)
                .IsRequired();

            builder.Property(attachment => attachment.UploadedAt)
                .IsRequired();

            builder.HasOne(attachment => attachment.Task)
                .WithMany(task => task.Attachments)
                .HasForeignKey(attachment => attachment.TaskId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(attachment => attachment.UploadedByUser)
                .WithMany(user => user.UploadedAttachments)
                .HasForeignKey(attachment => attachment.UploadedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(attachment => attachment.TaskId);
            builder.HasIndex(attachment => attachment.UploadedByUserId);

            builder.HasIndex(attachment => attachment.StoredFileName)
                .IsUnique();
        }
    }
}
