using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class UserConfiguration : IEntityTypeConfiguration<User>
    {
        public void Configure(EntityTypeBuilder<User> builder)
        {
            builder.ToTable("AspNetUsers");
            builder.HasKey(u => u.Id);
            builder.HasIndex(u => u.Email).IsUnique();
            builder.Property(u => u.FullName).IsRequired().HasMaxLength(100);
            builder.Property(u => u.Email).IsRequired().HasMaxLength(250);
            builder.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired(false);
            builder.Property(u => u.FullName).IsRequired().HasMaxLength(100);
            builder.Property(u => u.Email).IsRequired().HasMaxLength(250);

            builder.Property(user => user.FullName)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(user => user.Email)
                .IsRequired()
                .HasMaxLength(250);

            builder.HasOne(user => user.workSpaces)
                .WithMany(workspace => workspace.Members)
                .HasForeignKey(user => user.WorkspaceId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property(user => user.WorkspaceRole)
                .HasConversion<int>()
                .IsRequired()
                .HasDefaultValue(WorkspaceRole.Member);
        }
    }
}
