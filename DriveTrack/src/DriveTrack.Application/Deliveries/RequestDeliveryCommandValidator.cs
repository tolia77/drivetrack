using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed class RequestDeliveryCommandValidator : AbstractValidator<RequestDeliveryCommand>
{
    public RequestDeliveryCommandValidator()
    {
        RuleFor(command => command.Pickup)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED));

        // Separate rule: FluentValidation skips a child validator for a null property.
        RuleFor(command => command.Pickup!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(RequestDeliveryCommand.Pickup));

        RuleFor(command => command.Dropoff)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED));

        RuleFor(command => command.Dropoff!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(RequestDeliveryCommand.Dropoff));

        RuleFor(command => command.PackageDetails)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(CreateDeliveryCommandValidator.PackageDetailsMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_DETAILS_TOO_LONG));

        RuleFor(command => command.DeliveryNotes)
            .MaximumLength(CreateDeliveryCommandValidator.DeliveryNotesMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_NOTES_TOO_LONG));

        RuleFor(command => command.PackageWeightKg)
            .GreaterThan(0m).WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_NOT_POSITIVE))
            .LessThanOrEqualTo(CreateDeliveryCommandValidator.PackageWeightMaximum)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE));
    }
}
