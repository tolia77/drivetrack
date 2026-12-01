using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Reviews;
using FluentValidation.Results;

namespace DriveTrack.Application.Tests.Reviews;

public class ReviewValidationTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void A_rating_at_either_end_of_the_scale_is_accepted(int rating)
    {
        Assert.Empty(Create(rating, "добре"));
        Assert.Empty(Update(rating, "добре"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void A_rating_off_the_scale_is_refused_naming_the_field(int rating)
    {
        Assert.Contains(nameof(CreateReviewCommand.Rating), Fields(Create(rating, "добре")));
        Assert.Contains(nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE), Keys(Create(rating, "добре")));

        Assert.Contains(nameof(ReviewState.Rating), Fields(Update(rating, "добре")));
        Assert.Contains(nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE), Keys(Update(rating, "добре")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_review_with_no_text_is_refused_naming_the_field(string? text)
    {
        Assert.Contains(nameof(CreateReviewCommand.Text), Fields(Create(RatingScale.Default, text)));
        Assert.Contains(
            nameof(ErrorCode.REVIEW_TEXT_REQUIRED),
            Keys(Create(RatingScale.Default, text)));
    }

    [Fact]
    public void A_review_of_nothing_but_spaces_is_refused_as_empty_on_both_write_paths()
    {
        // The raw string, not pre-trimmed: the trim under test is the command's own.
        Assert.Contains(
            nameof(ErrorCode.REVIEW_TEXT_REQUIRED),
            Keys(new CreateReviewCommandValidator()
                .Validate(new CreateReviewCommand(DeliveryId: 7, RatingScale.Default, "   ").Trimmed())
                .Errors));

        Assert.Contains(
            nameof(ErrorCode.REVIEW_TEXT_REQUIRED),
            Keys(new ReviewStateValidator()
                .Validate(Merged(Optional<string>.Present("   ")))
                .Errors));
    }

    [Fact]
    public void A_review_of_exactly_the_column_width_with_trailing_whitespace_is_accepted_on_both_write_paths()
    {
        var text = new string('я', CreateReviewCommandValidator.TextMaximumLength) + " \r\n";

        Assert.Empty(new CreateReviewCommandValidator()
            .Validate(new CreateReviewCommand(DeliveryId: 7, RatingScale.Default, text).Trimmed())
            .Errors);

        var merged = Merged(Optional<string>.Present(text));

        Assert.Empty(new ReviewStateValidator().Validate(merged).Errors);

        Assert.Equal(CreateReviewCommandValidator.TextMaximumLength, merged.Text!.Length);
    }

    [Fact]
    public void A_review_of_exactly_the_column_width_is_accepted()
    {
        var text = new string('я', CreateReviewCommandValidator.TextMaximumLength);

        Assert.Empty(Create(RatingScale.Default, text));
        Assert.Empty(Update(RatingScale.Default, text));
    }

    [Fact]
    public void A_review_one_character_wider_than_the_column_is_refused_before_the_commit()
    {
        var text = new string('я', CreateReviewCommandValidator.TextMaximumLength + 1);

        Assert.Contains(nameof(CreateReviewCommand.Text), Fields(Create(RatingScale.Default, text)));
        Assert.Contains(nameof(ErrorCode.REVIEW_TEXT_TOO_LONG), Keys(Create(RatingScale.Default, text)));

        Assert.Contains(nameof(ReviewState.Text), Fields(Update(RatingScale.Default, text)));
        Assert.Contains(nameof(ErrorCode.REVIEW_TEXT_TOO_LONG), Keys(Update(RatingScale.Default, text)));
    }

    [Fact]
    public void An_edit_that_changes_only_the_rating_is_judged_against_the_stored_text()
    {
        var stored = new Review
        {
            DeliveryId = 7,
            ClientId = new Domain.Clients.ClientId(3),
            Rating = 2,
            Text = "було погано",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var merged = new UpdateReviewCommand(Optional<int>.Present(5), Optional<string>.Absent)
            .MergedOnto(stored);

        Assert.Equal(5, merged.Rating);
        Assert.Equal("було погано", merged.Text);
        Assert.Empty(new ReviewStateValidator().Validate(merged).Errors);
    }

    [Fact]
    public void An_edit_cannot_empty_a_review_by_sending_nothing_in_the_box()
    {
        var stored = new Review
        {
            DeliveryId = 7,
            ClientId = new Domain.Clients.ClientId(3),
            Rating = 4,
            Text = "було добре",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var merged = new UpdateReviewCommand(
                Optional<int>.Absent,
                Optional<string>.Present(null))
            .MergedOnto(stored);

        Assert.Equal(4, merged.Rating);
        Assert.Contains(
            nameof(ErrorCode.REVIEW_TEXT_REQUIRED),
            Keys(new ReviewStateValidator().Validate(merged).Errors));
    }

    [Fact]
    public void The_review_page_is_bounded_like_every_other_list_in_the_product()
    {
        var validator = new ListReviewsQueryValidator();

        Assert.Empty(validator.Validate(new ListReviewsQuery(0, 1)).Errors);
        Assert.Empty(validator
            .Validate(new ListReviewsQuery(0, ListReviewsQueryValidator.MaximumLimit))
            .Errors);

        Assert.NotEmpty(validator.Validate(new ListReviewsQuery(-1, 10)).Errors);
        Assert.NotEmpty(validator.Validate(new ListReviewsQuery(0, 0)).Errors);
        Assert.NotEmpty(validator
            .Validate(new ListReviewsQuery(0, ListReviewsQueryValidator.MaximumLimit + 1))
            .Errors);
    }

    private static ReviewState Merged(Optional<string> text) =>
        new UpdateReviewCommand(Optional<int>.Absent, text).MergedOnto(new Review
        {
            DeliveryId = 7,
            ClientId = new Domain.Clients.ClientId(3),
            Rating = RatingScale.Default,
            Text = "було добре",
            CreatedAt = DateTimeOffset.UnixEpoch,
        });

    private static IReadOnlyList<ValidationFailure> Create(int rating, string? text) =>
        new CreateReviewCommandValidator()
            .Validate(new CreateReviewCommand(DeliveryId: 7, rating, text))
            .Errors;

    private static IReadOnlyList<ValidationFailure> Update(int rating, string? text) =>
        new ReviewStateValidator().Validate(new ReviewState(rating, text)).Errors;

    private static string[] Fields(IEnumerable<ValidationFailure> failures) =>
    [
        .. failures.Select(failure => failure.PropertyName).Distinct(StringComparer.Ordinal),
    ];

    private static string[] Keys(IEnumerable<ValidationFailure> failures) =>
    [
        .. failures.Select(failure => failure.ErrorMessage).Distinct(StringComparer.Ordinal),
    ];
}
