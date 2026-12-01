using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Shifts;

/// <summary>Strictly greater: a zero-length shift is a mistake. Future starts with no end are refused by ShiftService.</summary>
public sealed class CreateShiftCommandValidator : AbstractValidator<CreateShiftCommand>
{
    public CreateShiftCommandValidator() =>
        RuleFor(command => command.EndedAt)
            .Must((command, endedAt) => endedAt is null || endedAt > command.StartedAt)
                .WithMessage(nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED));
}
