using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Deliveries;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed class AddDeliveryNoteCommandValidator : AbstractValidator<AddDeliveryNoteCommand>
{
    public AddDeliveryNoteCommandValidator() =>
        RuleFor(command => command.Note)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))

            .Must(TimelineEntry.NoteFits)
                .WithMessage(nameof(ErrorCode.DELIVERY_NOTE_TOO_LONG));
}
