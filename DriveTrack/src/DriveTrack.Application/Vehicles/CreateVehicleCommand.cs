namespace DriveTrack.Application.Vehicles;

public sealed record CreateVehicleCommand(
    string? Model,
    string? LicensePlate,
    decimal CapacityKg,
    int Mileage,
    DateOnly? NextMaintenanceDate);
