using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Accounts.Profile;

public sealed class ChangePasswordCommandValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordCommandValidator()
    {
        // Not AUTH_PASSWORD_TOO_WEAK: a missing or over-long password is not a weak one.
        RuleFor(command => command.CurrentPassword)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(RegisterClientCommandValidator.PasswordMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));

        RuleFor(command => command.NewPassword)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK))
            .MaximumLength(RegisterClientCommandValidator.PasswordMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));

        RuleFor(command => command.NewPasswordConfirmation)
            .Equal(command => command.NewPassword)
            .WithMessage(nameof(ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH));
    }
}
