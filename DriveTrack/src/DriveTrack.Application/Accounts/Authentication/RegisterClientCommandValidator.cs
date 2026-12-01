using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Accounts.Authentication;

public sealed class RegisterClientCommandValidator : AbstractValidator<RegisterClientCommand>
{
    // E.164: a plus, a non-zero country digit, then 7-14 more digits.
    public const string PhoneNumberPattern = @"^\+[1-9]\d{7,14}$";

    // Lengths match the database columns.
    public const int NameMaximumLength = 100;

    public const int EmailMaximumLength = 256;

    public const int PhoneNumberMaximumLength = 32;

    // Bounds the slow hashing work an anonymous caller can request.
    public const int PasswordMaximumLength = 128;

    public RegisterClientCommandValidator()
    {
        // WithMessage applies only to the rule just before it, so every rule states its own key.
        RuleFor(command => command.FirstName)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(NameMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_FIRST_NAME_TOO_LONG));

        RuleFor(command => command.LastName)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(NameMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG));

        RuleFor(command => command.Email)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID))
            .MaximumLength(EmailMaximumLength).WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID))
            .EmailAddress().WithMessage(nameof(ErrorCode.AUTH_EMAIL_INVALID));

        RuleFor(command => command.PhoneNumber)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID))
            .MaximumLength(PhoneNumberMaximumLength)
                .WithMessage(nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID))
            .Matches(PhoneNumberPattern).WithMessage(nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));

        // Password strength is enforced by Identity's policy, not here.
        RuleFor(command => command.Password)
            .NotEmpty().WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK))
            .MaximumLength(PasswordMaximumLength).WithMessage(nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));

        RuleFor(command => command.PasswordConfirmation)
            .Equal(command => command.Password)
            .WithMessage(nameof(ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH));
    }
}
