using DriveTrack.Application.Common;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Application.Reviews;

public sealed record UpdateReviewCommand(Optional<int> Rating, Optional<string> Text)
{
    // Trims like CreateReviewCommand.Trimmed, so both paths validate exactly what they store.
    internal ReviewState MergedOnto(Review review)
    {
        ArgumentNullException.ThrowIfNull(review);

        return new ReviewState(Rating.Or(review.Rating), Text.Or(review.Text)?.Trim());
    }
}
