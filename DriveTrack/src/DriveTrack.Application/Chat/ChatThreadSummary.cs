
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Chat;

public sealed record ChatThreadSummary(
    DriverId DriverId,
    string DriverName,
    string? VehicleModel,
    string? VehicleLicensePlate,
    bool OnDuty);
