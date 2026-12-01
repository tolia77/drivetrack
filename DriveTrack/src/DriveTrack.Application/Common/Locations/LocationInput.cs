using FluentValidation;

namespace DriveTrack.Application.Common.Locations;

/// <summary>
/// Bound instead of <see cref="MapLocation"/>, whose throwing constructor would turn a bad coordinate
/// into a 500 during model binding. Nullable so an omitted coordinate is not (0, 0).
/// </summary>
public sealed record LocationInput(double? Latitude, double? Longitude);
