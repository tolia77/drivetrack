using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Deliveries;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

// Transitions are judged by Delivery.NextStatuses (409), not here. IsInEnum is needed because the
// JSON enum converter allows integers, so {"status": 42} binds to an undefined member.
public sealed class ChangeDeliveryStatusCommandValidator : AbstractValidator<ChangeDeliveryStatusCommand>
{
    public ChangeDeliveryStatusCommandValidator()
    {
        RuleFor(command => command.Status)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .IsInEnum().WithMessage(nameof(ErrorCode.DELIVERY_STATUS_UNKNOWN));

        RuleFor(command => command.Note)
            .Must(TimelineEntry.NoteFits).WithMessage(nameof(ErrorCode.DELIVERY_NOTE_TOO_LONG));
    }
}
