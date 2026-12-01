using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Reviews;
using FluentValidation;

namespace DriveTrack.Application.Reviews;

public sealed class ReviewStateValidator : AbstractValidator<ReviewState>
{
    public ReviewStateValidator()
    {
        RuleFor(state => state.Rating)
            .InclusiveBetween(RatingScale.Minimum, RatingScale.Maximum)
                .WithMessage(nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE));

        RuleFor(state => state.Text)
            .NotEmpty().WithMessage(nameof(ErrorCode.REVIEW_TEXT_REQUIRED))
            .MaximumLength(CreateReviewCommandValidator.TextMaximumLength)
                .WithMessage(nameof(ErrorCode.REVIEW_TEXT_TOO_LONG));
    }
}
