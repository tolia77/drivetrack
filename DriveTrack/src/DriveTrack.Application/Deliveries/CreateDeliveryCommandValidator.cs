using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed class CreateDeliveryCommandValidator : AbstractValidator<CreateDeliveryCommand>
{
    public const int PackageDetailsMaximumLength = 1000;

    public const int DeliveryNotesMaximumLength = 1000;

    // The largest value numeric(10, 3) can hold.
    public const decimal PackageWeightMaximum = 9_999_999.999m;

    public CreateDeliveryCommandValidator()
    {
        RuleFor(command => command.Pickup)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED));

        // Separate rule: FluentValidation skips a child validator for a null property.
        RuleFor(command => command.Pickup!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(CreateDeliveryCommand.Pickup));

        RuleFor(command => command.Dropoff)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED));

        RuleFor(command => command.Dropoff!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(CreateDeliveryCommand.Dropoff));

        RuleFor(command => command.PackageDetails)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(PackageDetailsMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_DETAILS_TOO_LONG));

        RuleFor(command => command.DeliveryNotes)
            .MaximumLength(DeliveryNotesMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_NOTES_TOO_LONG));

        RuleFor(command => command.PackageWeightKg)
            .GreaterThan(0m).WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_NOT_POSITIVE))
            .LessThanOrEqualTo(PackageWeightMaximum)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE));

        RuleFor(command => command.WindowLatestAt)
            .Must((command, latest) => IsOrderedWindow(command.WindowEarliestAt, latest))
                .WithMessage(nameof(ErrorCode.DELIVERY_WINDOW_ENDS_BEFORE_IT_STARTS));
    }

    public static bool IsOrderedWindow(DateTimeOffset? earliest, DateTimeOffset? latest) =>
        earliest is not { } from || latest is not { } to || from < to;
}
