using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed class SearchPlacesQueryValidator : AbstractValidator<SearchPlacesQuery>
{
    // Keeps every keystroke from becoming a request to the public geocoder.
    public const int MinimumLength = 3;

    public SearchPlacesQueryValidator() =>
        RuleFor(query => query.Query)
            .Must(IsLongEnough).WithMessage(nameof(ErrorCode.DELIVERY_PLACE_QUERY_TOO_SHORT));

    private static bool IsLongEnough(string? query) =>
        !string.IsNullOrWhiteSpace(query) && query.Trim().Length >= MinimumLength;
}
