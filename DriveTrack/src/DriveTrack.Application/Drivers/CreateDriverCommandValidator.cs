using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Drivers;

public sealed class CreateDriverCommandValidator : AbstractValidator<CreateDriverCommand>
{
    public const int LicenseNumberMaximumLength = 50;

    public CreateDriverCommandValidator()
    {
        RuleFor(command => command.FirstName)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => FitsTrimmed(value, RegisterClientCommandValidator.NameMaximumLength))
                .WithMessage(nameof(ErrorCode.AUTH_FIRST_NAME_TOO_LONG));

        RuleFor(command => command.LastName)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => FitsTrimmed(value, RegisterClientCommandValidator.NameMaximumLength))
                .WithMessage(nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG));

        RuleFor(command => command.Email)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID))
            .Must(value => FitsTrimmed(value, RegisterClientCommandValidator.EmailMaximumLength))
                .WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID))
            .EmailAddress().WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID));

        // Strength is Identity's policy; here only presence and a ceiling.
        RuleFor(command => command.Password)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK))
            .MaximumLength(RegisterClientCommandValidator.PasswordMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));

        RuleFor(command => command.LicenseNumber)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(value => FitsTrimmed(value, LicenseNumberMaximumLength))
                .WithMessage(nameof(ErrorCode.FLEET_LICENSE_NUMBER_TOO_LONG));
    }

    // Lengths are judged trimmed because the service stores the text trimmed.
    internal static bool FitsTrimmed(string? value, int maximumLength) =>
        value is null || value.Trim().Length <= maximumLength;
}
