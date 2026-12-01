namespace DriveTrack.Domain.Vehicles;

// One driver per vehicle is enforced by a filtered unique index on drivers.vehicle_id, not in code.
public sealed class Vehicle
{
    public int Id { get; set; }

    public required string Model { get; set; }

    public required string LicensePlate { get; set; }

    public decimal CapacityKg { get; set; }

    public int Mileage { get; set; }

    public DateOnly? NextMaintenanceDate { get; set; }
}
