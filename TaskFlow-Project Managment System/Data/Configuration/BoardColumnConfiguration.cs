using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow_Project_Managment_System.Models.Entities;

namespace TaskFlow_Project_Managment_System.Data.Configuration
{
    public class BoardColumnConfiguration : IEntityTypeConfiguration<BoardColumn>
    {
        public void Configure(EntityTypeBuilder<BoardColumn> builder)
        {
            builder.ToTable("BoardColumns");
            builder.HasKey(column => column.Id);

            builder.Property(column => column.Title)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(column => column.Status)
                .HasConversion<int>()
                .IsRequired();

            builder.HasOne(column => column.Board)
                .WithMany(board => board.Columns)
                .HasForeignKey(column => column.BoardId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(column => new
            {
                column.BoardId,
                column.Order
            }).IsUnique();
        }
    }
}
