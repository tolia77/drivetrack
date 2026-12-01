
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Dashboard;

public sealed record DashboardDriver(
    DriverId Id,
    string Name,
    string? VehicleModel,
    string? VehicleLicensePlate,
    double? Rating,
    int ReviewCount,
    bool OnDuty);
