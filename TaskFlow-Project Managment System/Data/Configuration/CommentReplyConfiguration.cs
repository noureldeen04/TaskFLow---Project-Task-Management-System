using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class CommentReplyConfiguration : IEntityTypeConfiguration<CommentReply>
    {
        public void Configure(EntityTypeBuilder<CommentReply> builder)
        {
            builder.ToTable("CommentReplies");
            builder.HasKey(reply => reply.Id);

            builder.Property(reply => reply.Content)
                .IsRequired()
                .HasMaxLength(4000);

            builder.Property(reply => reply.CreatedAt)
                .IsRequired();

            builder.HasOne(reply => reply.Comment)
                .WithMany(comment => comment.Replies)
                .HasForeignKey(reply => reply.CommentId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(reply => reply.User)
                .WithMany(user => user.CommentReplies)
                .HasForeignKey(reply => reply.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(reply => reply.CommentId);
            builder.HasIndex(reply => reply.UserId);
        }
    }
}
