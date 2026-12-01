using DriveTrack.Application.Common;
using FluentValidation;

namespace DriveTrack.Application.Drivers;

public sealed record ListDriversQuery(
    int Offset,
    int Limit,
    string? Sort = null,
    bool Descending = false,
    string? Search = null);

public enum DriverSort
{
    FirstName,

    LastName,

    Email,

    LicenseNumber,

    // Drivers with no vehicle sort last in both directions.
    Vehicle,

    // Unrated drivers sort last in both directions.
    Rating,
}
