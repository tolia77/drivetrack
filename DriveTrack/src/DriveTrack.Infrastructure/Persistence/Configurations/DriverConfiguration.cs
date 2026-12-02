using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.ToTable("Drivers");

        builder.HasKey(driver => driver.Id);
        builder.Property(driver => driver.Id).ValueGeneratedOnAdd();

        builder.Property(driver => driver.LicenseNumber).HasMaxLength(50).IsRequired();

        builder.HasIndex(driver => driver.UserId).IsUnique();

        // Numbers are normalized on write, so this case-sensitive index enforces case-insensitive uniqueness.
        builder.HasIndex(driver => driver.LicenseNumber).IsUnique();

        // Filtered so many drivers may hold none. Raw SQL, so it names the column: the naming convention never rewrites strings.
        builder.HasIndex(driver => driver.VehicleId)
            .IsUnique()
            .HasFilter("vehicle_id IS NOT NULL");

        builder.HasOne(driver => driver.Vehicle)
            .WithMany()
            .HasForeignKey(driver => driver.VehicleId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
