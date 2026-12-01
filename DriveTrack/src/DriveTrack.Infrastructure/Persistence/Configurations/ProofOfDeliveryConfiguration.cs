using DriveTrack.Domain.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class ProofOfDeliveryConfiguration : IEntityTypeConfiguration<ProofOfDelivery>
{
    public void Configure(EntityTypeBuilder<ProofOfDelivery> builder)
    {
        builder.ToTable("ProofOfDeliveries");

        builder.HasKey(proof => proof.Id);

        builder.Property(proof => proof.RecipientName).HasMaxLength(200).IsRequired();

        builder.OwnsOne(proof => proof.CaptureLocation, location =>
        {
            location.Property(value => value.Latitude).HasColumnName("CaptureLatitude");
            location.Property(value => value.Longitude).HasColumnName("CaptureLongitude");
            location.Property(value => value.Address)
                .HasColumnName("CaptureAddress")
                .HasMaxLength(500);
            location.Property(value => value.AddressResolvedAt)
                .HasColumnName("CaptureAddressResolvedAt");
        });

        builder.Navigation(proof => proof.CaptureLocation).IsRequired();

        // One-to-one is what produces the unique index on delivery_id.
        builder.HasOne<Delivery>()
            .WithOne(delivery => delivery.ProofOfDelivery)
            .HasForeignKey<ProofOfDelivery>(proof => proof.DeliveryId)
            .OnDelete(DeleteBehavior.Cascade);

        // The set-null FK is in the migration; this index keeps that set-null from scanning the table.
        builder.HasIndex(proof => proof.CapturedByUserId);
    }
}
