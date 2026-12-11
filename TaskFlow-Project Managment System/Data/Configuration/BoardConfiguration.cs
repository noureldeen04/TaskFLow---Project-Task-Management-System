using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class BoardConfiguration : IEntityTypeConfiguration<Board>
    {
        public void Configure(EntityTypeBuilder<Board> builder)
        {
            builder.ToTable("Boards");
            builder.HasKey(board => board.Id);

            builder.Property(board => board.Title)
                .IsRequired()
                .HasMaxLength(150);

            builder.Property(board => board.Description)
                .HasMaxLength(500);

            builder.HasOne(board => board.Project)
                .WithMany(project => project.Boards)
                .HasForeignKey(board => board.ProjectId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
