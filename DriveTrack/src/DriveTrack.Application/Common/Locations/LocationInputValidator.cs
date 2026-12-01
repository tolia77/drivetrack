using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Common.Locations;

/// <summary>Duplicates <see cref="MapLocation"/>'s ranges deliberately, so failures carry a field name.</summary>
public sealed class LocationInputValidator : AbstractValidator<LocationInput>
{
    public LocationInputValidator()
    {
        // Positive range tests so NaN fails too.
        RuleFor(location => location.Latitude)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(latitude => latitude is not { } value || (value >= -90 && value <= 90))
                .WithMessage(nameof(ErrorCode.COMMON_COORDINATE_OUT_OF_RANGE));

        RuleFor(location => location.Longitude)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(longitude => longitude is not { } value || (value >= -180 && value <= 180))
                .WithMessage(nameof(ErrorCode.COMMON_COORDINATE_OUT_OF_RANGE));
    }
}
