using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

// Only ever given MergedOnto's result, so every field is present. Property names are overridden so an
// error names PackageWeightKg rather than PackageWeightKg.Value.
public sealed class UpdateDeliveryCommandValidator : AbstractValidator<UpdateDeliveryCommand>
{
    public UpdateDeliveryCommandValidator()
    {
        RuleFor(command => command.Pickup.Value)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.Pickup));

        RuleFor(command => command.Pickup.Value!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(UpdateDeliveryCommand.Pickup));

        RuleFor(command => command.Dropoff.Value)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.Dropoff));

        RuleFor(command => command.Dropoff.Value!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(UpdateDeliveryCommand.Dropoff));

        RuleFor(command => command.PackageDetails.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(CreateDeliveryCommandValidator.PackageDetailsMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_DETAILS_TOO_LONG))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.PackageDetails));

        RuleFor(command => command.DeliveryNotes.Value)
            .MaximumLength(CreateDeliveryCommandValidator.DeliveryNotesMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_NOTES_TOO_LONG))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.DeliveryNotes));

        RuleFor(command => command.PackageWeightKg.Value)
            .GreaterThan(0m).WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_NOT_POSITIVE))
            .LessThanOrEqualTo(CreateDeliveryCommandValidator.PackageWeightMaximum)
                .WithMessage(nameof(ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.PackageWeightKg));

        RuleFor(command => command.WindowLatestAt.Value)
            .Must((command, latest) => CreateDeliveryCommandValidator.IsOrderedWindow(
                command.WindowEarliestAt.Value,
                latest))
                .WithMessage(nameof(ErrorCode.DELIVERY_WINDOW_ENDS_BEFORE_IT_STARTS))
            .OverridePropertyName(nameof(UpdateDeliveryCommand.WindowLatestAt));
    }
}
