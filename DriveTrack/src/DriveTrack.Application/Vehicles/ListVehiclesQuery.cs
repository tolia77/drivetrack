namespace DriveTrack.Application.Vehicles;

public sealed record ListVehiclesQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false,
    string? Search = null);

public enum VehicleSort
{
    Model,

    LicensePlate,

    CapacityKg,
}
