namespace DriveTrack.Application.Vehicles;

public sealed record VehicleSummary(
    int Id,
    string Model,
    string LicensePlate,
    decimal CapacityKg,
    int Mileage,
    DateOnly? NextMaintenanceDate);
