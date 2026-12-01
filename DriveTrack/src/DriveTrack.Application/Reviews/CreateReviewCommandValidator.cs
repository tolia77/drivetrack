using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Reviews;
using FluentValidation;

namespace DriveTrack.Application.Reviews;

public sealed class CreateReviewCommandValidator : AbstractValidator<CreateReviewCommand>
{
    public const int TextMaximumLength = 2000;

    public CreateReviewCommandValidator()
    {
        RuleFor(command => command.Rating)
            .InclusiveBetween(RatingScale.Minimum, RatingScale.Maximum)
                .WithMessage(nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE));

        RuleFor(command => command.Text)
            .NotEmpty().WithMessage(nameof(ErrorCode.REVIEW_TEXT_REQUIRED))
            .MaximumLength(TextMaximumLength).WithMessage(nameof(ErrorCode.REVIEW_TEXT_TOO_LONG));
    }
}
