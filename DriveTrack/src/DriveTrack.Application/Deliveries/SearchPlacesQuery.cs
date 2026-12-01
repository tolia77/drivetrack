using DriveTrack.Application.Common;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed record SearchPlacesQuery(string? Query);
