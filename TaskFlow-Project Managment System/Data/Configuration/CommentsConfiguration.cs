using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class CommentsConfiguration : IEntityTypeConfiguration<Comments>
    {
        public void Configure(EntityTypeBuilder<Comments> builder)
        {
            builder.ToTable("Comments");
            builder.HasKey(comment => comment.Id);

            builder.Property(comment => comment.Content)
                .IsRequired()
                .HasMaxLength(4000);

            builder.Property(comment => comment.CreatedAt)
                .IsRequired();

            builder.HasOne(comment => comment.Task)
                .WithMany(task => task.comments)
                .HasForeignKey(comment => comment.TaskId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(comment => comment.TaskId);

            builder.HasOne(comment => comment.User)
                .WithMany(user => user.comments)
                .HasForeignKey(comment => comment.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
