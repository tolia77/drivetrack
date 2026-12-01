namespace DriveTrack.Application.Shifts;

public sealed record ShiftState(DateTimeOffset StartedAt, DateTimeOffset? EndedAt);
