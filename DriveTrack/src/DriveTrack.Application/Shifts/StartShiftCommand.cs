
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Shifts;

/// <summary>No instant: the service uses the clock, so a start cannot be backdated.</summary>
public sealed record StartShiftCommand(DriverId DriverId);
