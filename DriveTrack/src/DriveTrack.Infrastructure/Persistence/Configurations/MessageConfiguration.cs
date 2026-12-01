using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("Messages");

        builder.HasKey(message => message.Id);

        builder.Property(message => message.Text).HasMaxLength(2000).IsRequired();

        // No navigation back from Driver, so chat stays severable.
        builder.HasOne<Driver>()
            .WithMany()
            .HasForeignKey(message => message.DriverId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(message => new { message.DriverId, message.SentAt });

        // The set-null FK is in the migration; this index keeps that set-null from scanning the table.
        builder.HasIndex(message => message.SenderUserId);
    }
}
