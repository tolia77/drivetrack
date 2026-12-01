namespace DriveTrack.Application.Dashboard;

public sealed record DashboardVehicle(
    int Id,
    string Model,
    string LicensePlate,
    DateOnly? NextMaintenanceDate,
    int Mileage);
