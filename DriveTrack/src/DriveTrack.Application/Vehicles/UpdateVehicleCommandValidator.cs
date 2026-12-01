using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Vehicles;

// Only ever given MergedOnto's result, so every field is present. Property names are overridden so
// errors name "LicensePlate" rather than "LicensePlate.Value".
public sealed class UpdateVehicleCommandValidator : AbstractValidator<UpdateVehicleCommand>
{
    public UpdateVehicleCommandValidator()
    {
        RuleFor(command => command.Model.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => CreateVehicleCommandValidator.FitsTrimmed(
                value,
                CreateVehicleCommandValidator.ModelMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_MODEL_TOO_LONG))
            .OverridePropertyName(nameof(UpdateVehicleCommand.Model));

        RuleFor(command => command.LicensePlate.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => CreateVehicleCommandValidator.FitsTrimmed(
                value,
                CreateVehicleCommandValidator.LicensePlateMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_LICENSE_PLATE_TOO_LONG))
            .OverridePropertyName(nameof(UpdateVehicleCommand.LicensePlate));

        RuleFor(command => command.CapacityKg.Value)
            .GreaterThan(0m).WithMessage(nameof(ErrorCode.FLEET_CAPACITY_NOT_POSITIVE))
            .LessThanOrEqualTo(CreateVehicleCommandValidator.CapacityMaximum)
                .WithMessage(nameof(ErrorCode.FLEET_CAPACITY_TOO_LARGE))
            .OverridePropertyName(nameof(UpdateVehicleCommand.CapacityKg));

        RuleFor(command => command.Mileage.Value)
            .GreaterThanOrEqualTo(0).WithMessage(nameof(ErrorCode.FLEET_MILEAGE_NEGATIVE))
            .OverridePropertyName(nameof(UpdateVehicleCommand.Mileage));
    }
}
