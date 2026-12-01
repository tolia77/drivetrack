using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class DeliveryConfiguration : IEntityTypeConfiguration<Delivery>
{
    public void Configure(EntityTypeBuilder<Delivery> builder)
    {
        builder.ToTable("Deliveries", table =>
        {
            table.HasCheckConstraint("CK_Deliveries_PackageWeightKg", "package_weight_kg > 0");

            table.HasCheckConstraint(
                "CK_Deliveries_DeliveryWindow",
                "window_earliest_at IS NULL OR window_latest_at IS NULL "
                + "OR window_earliest_at < window_latest_at");
        });

        builder.HasKey(delivery => delivery.Id);

        // Optimistic concurrency on PostgreSQL's xmin (shadow property, no real column): the loser of two
        // racing status changes becomes a 409 instead of a duplicate timeline entry and email.
        builder.Property<uint>("Version").IsRowVersion();

        builder.Property(delivery => delivery.PackageDetails).HasMaxLength(1000).IsRequired();
        builder.Property(delivery => delivery.DeliveryNotes).HasMaxLength(1000);
        builder.Property(delivery => delivery.PackageWeightKg).HasPrecision(10, 3);

        // Stored as the member name, so reordering the enum cannot remap rows.
        builder.Property(delivery => delivery.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        ConfigureLocation(builder, delivery => delivery.PickupLocation, "Pickup");
        ConfigureLocation(builder, delivery => delivery.DropoffLocation, "Dropoff");

        builder.HasOne<Client>()
            .WithMany(client => client.Deliveries)
            .HasForeignKey(delivery => delivery.ClientId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<Driver>()
            .WithMany(driver => driver.Deliveries)
            .HasForeignKey(delivery => delivery.DriverId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(delivery => delivery.ClientId);
        builder.HasIndex(delivery => delivery.DriverId);
        builder.HasIndex(delivery => delivery.Status);
    }

    private static void ConfigureLocation(
        EntityTypeBuilder<Delivery> builder,
        System.Linq.Expressions.Expression<Func<Delivery, Domain.Common.Location?>> navigation,
        string prefix)
    {
        builder.OwnsOne(navigation, location =>
        {
            location.Property(value => value.Latitude).HasColumnName($"{prefix}Latitude");
            location.Property(value => value.Longitude).HasColumnName($"{prefix}Longitude");
            location.Property(value => value.Address)
                .HasColumnName($"{prefix}Address")
                .HasMaxLength(500);
            location.Property(value => value.AddressResolvedAt)
                .HasColumnName($"{prefix}AddressResolvedAt");
        });

        builder.Navigation(navigation).IsRequired();
    }
}
