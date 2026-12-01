using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Drivers;

public sealed record DriverSummary(
    DriverId Id,
    UserId UserId,
    string FirstName,
    string LastName,
    string Email,
    string LicenseNumber,
    int? VehicleId,
    string? VehicleModel,
    string? VehicleLicensePlate,
    double? Rating,
    int ReviewCount,
    bool OnDuty);
