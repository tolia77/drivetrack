using DriveTrack.Domain.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

/// <summary>
/// Every property is mapped explicitly because they are get-only and convention would find none.
/// Append-only is enforced by a trigger in the DomainModel migration, not here.
/// </summary>
internal sealed class TimelineEntryConfiguration : IEntityTypeConfiguration<TimelineEntry>
{
    public void Configure(EntityTypeBuilder<TimelineEntry> builder)
    {
        builder.ToTable("TimelineEntries");

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedOnAdd();

        builder.Property(entry => entry.DeliveryId);
        builder.Property(entry => entry.ActorUserId);
        builder.Property(entry => entry.OccurredAt);

        builder.Property(entry => entry.ActorDisplayName)
            .HasMaxLength(TimelineEntry.ActorDisplayNameMaximumLength)
            .IsRequired();
        builder.Property(entry => entry.ActorRole)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(entry => entry.PreviousStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.NewStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.Note).HasMaxLength(TimelineEntry.NoteMaximumLength);

        builder.HasOne<Delivery>()
            .WithMany()
            .HasForeignKey(entry => entry.DeliveryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entry => new { entry.DeliveryId, entry.OccurredAt });

        // The set-null FK is in the migration; this index keeps that set-null from scanning the table.
        builder.HasIndex(entry => entry.ActorUserId);
    }
}
