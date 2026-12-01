using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class NotificationAttemptConfiguration : IEntityTypeConfiguration<NotificationAttempt>
{
    public void Configure(EntityTypeBuilder<NotificationAttempt> builder)
    {
        builder.ToTable("NotificationAttempts");

        builder.HasKey(attempt => attempt.Id);

        builder.Property(attempt => attempt.Kind)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(attempt => attempt.Outcome)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(attempt => attempt.Recipient).HasMaxLength(256).IsRequired();
        builder.Property(attempt => attempt.Error).HasMaxLength(1000);

        // No navigation: attempts are written after the delivery's transaction commits.
        builder.HasOne<Delivery>()
            .WithMany()
            .HasForeignKey(attempt => attempt.DeliveryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(attempt => attempt.DeliveryId);
    }
}
