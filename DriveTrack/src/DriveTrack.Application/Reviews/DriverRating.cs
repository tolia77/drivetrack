
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Reviews;

// Derived on demand, never stored; a driver with no reviews has no row rather than a zero.
public sealed record DriverRating(DriverId DriverId, double Average, int ReviewCount);
