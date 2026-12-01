using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Drivers;

public sealed class UpdateDriverCommandValidator : AbstractValidator<UpdateDriverCommand>
{
    // OverridePropertyName makes errors name "LicenseNumber", not "LicenseNumber.Value", so forms can match them.
    public UpdateDriverCommandValidator()
    {
        RuleFor(command => command.FirstName.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => CreateDriverCommandValidator.FitsTrimmed(
                value,
                RegisterClientCommandValidator.NameMaximumLength))
                .WithMessage(nameof(ErrorCode.AUTH_FIRST_NAME_TOO_LONG))
            .OverridePropertyName(nameof(UpdateDriverCommand.FirstName));

        RuleFor(command => command.LastName.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => CreateDriverCommandValidator.FitsTrimmed(
                value,
                RegisterClientCommandValidator.NameMaximumLength))
                .WithMessage(nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG))
            .OverridePropertyName(nameof(UpdateDriverCommand.LastName));

        RuleFor(command => command.LicenseNumber.Value)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => CreateDriverCommandValidator.FitsTrimmed(
                value,
                CreateDriverCommandValidator.LicenseNumberMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_LICENSE_NUMBER_TOO_LONG))
            .OverridePropertyName(nameof(UpdateDriverCommand.LicenseNumber));
    }
}
