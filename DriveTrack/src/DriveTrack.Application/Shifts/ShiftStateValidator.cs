using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using FluentValidation;

namespace DriveTrack.Application.Shifts;

/// <summary>
/// Validates the merged state, not the payload. The rule is stated on both ends so whichever field
/// the edit moved gets the error.
/// </summary>
public sealed class ShiftStateValidator : AbstractValidator<ShiftState>
{
    public ShiftStateValidator()
    {
        RuleFor(state => state.StartedAt)
            .Must((state, startedAt) => state.EndedAt is null || state.EndedAt > startedAt)
                .WithMessage(nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED));

        RuleFor(state => state.EndedAt)
            .Must((state, endedAt) => endedAt is null || endedAt > state.StartedAt)
                .WithMessage(nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED));
    }
}
