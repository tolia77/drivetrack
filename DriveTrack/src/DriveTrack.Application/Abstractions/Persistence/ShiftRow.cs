using DriveTrack.Application.Common;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Shifts;

namespace DriveTrack.Application.Abstractions.Persistence;

public sealed record ShiftRow(Shift Shift, string DriverName);
