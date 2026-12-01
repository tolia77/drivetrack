using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Shifts;
using DriveTrack.Domain.Vehicles;

namespace DriveTrack.Domain.Drivers;

// Id is a surrogate distinct from UserId, so confusing the two typed ids is a real bug the compiler catches.
public sealed class Driver
{
    public DriverId Id { get; set; }

    public required UserId UserId { get; set; }

    public required string LicenseNumber { get; set; }

    public int? VehicleId { get; set; }

    public Vehicle? Vehicle { get; set; }

    public ICollection<Shift> Shifts { get; } = [];

    public ICollection<Delivery> Deliveries { get; } = [];

    // Deliberately no Messages collection: chat stays severable.
}
