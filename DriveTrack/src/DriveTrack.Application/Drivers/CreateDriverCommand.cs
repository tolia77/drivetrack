namespace DriveTrack.Application.Drivers;

public sealed record CreateDriverCommand(
    string? FirstName,
    string? LastName,
    string? Email,
    string? Password,
    string? LicenseNumber,
    int? VehicleId);
