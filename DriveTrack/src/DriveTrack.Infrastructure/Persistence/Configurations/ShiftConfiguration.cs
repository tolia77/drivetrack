using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("Shifts");

        builder.HasKey(shift => shift.Id);

        // Enforces one open shift per driver under concurrency. Raw SQL, so it names the column; the
        // filter is the definition of open, so nothing time-dependent may appear in it.
        builder.HasIndex(shift => shift.DriverId)
            .IsUnique()
            .HasFilter("ended_at IS NULL")
            .HasDatabaseName("IX_Shifts_DriverId_Open");

        builder.HasOne<Driver>()
            .WithMany(driver => driver.Shifts)
            .HasForeignKey(shift => shift.DriverId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
