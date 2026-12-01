using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Chat;

// The service trims before validating, so these rules judge the stored string.
public sealed class SendMessageCommandValidator : AbstractValidator<SendMessageCommand>
{
    // Mirrors the messages.text column length in MessageConfiguration.
    public const int TextMaximumLength = 2000;

    public SendMessageCommandValidator() =>
        RuleFor(command => command.Text)
            .NotEmpty().WithMessage(nameof(ErrorCode.CHAT_MESSAGE_TEXT_REQUIRED))
            .MaximumLength(TextMaximumLength)
                .WithMessage(nameof(ErrorCode.CHAT_MESSAGE_TEXT_TOO_LONG));
}
