using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Vehicles;

// Lengths are judged on trimmed text because the service stores it trimmed.
public sealed class CreateVehicleCommandValidator : AbstractValidator<CreateVehicleCommand>
{
    // Lengths match the database columns.
    public const int ModelMaximumLength = 100;

    public const int LicensePlateMaximumLength = 20;

    // The largest value numeric(10, 2) can hold.
    public const decimal CapacityMaximum = 99_999_999.99m;

    public CreateVehicleCommandValidator()
    {
        RuleFor(command => command.Model)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => FitsTrimmed(value, ModelMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_MODEL_TOO_LONG));

        // Deliberately no plate format rule.
        RuleFor(command => command.LicensePlate)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => FitsTrimmed(value, LicensePlateMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_LICENSE_PLATE_TOO_LONG));

        RuleFor(command => command.CapacityKg)
            .GreaterThan(0m).WithMessage(nameof(ErrorCode.FLEET_CAPACITY_NOT_POSITIVE))
            .LessThanOrEqualTo(CapacityMaximum)
                .WithMessage(nameof(ErrorCode.FLEET_CAPACITY_TOO_LARGE));

        // Zero is legal, and an edit may lower the reading to correct a typo.
        RuleFor(command => command.Mileage)
            .GreaterThanOrEqualTo(0).WithMessage(nameof(ErrorCode.FLEET_MILEAGE_NEGATIVE));
    }

    internal static bool FitsTrimmed(string? value, int maximumLength) =>
        value is null || value.Trim().Length <= maximumLength;
}
