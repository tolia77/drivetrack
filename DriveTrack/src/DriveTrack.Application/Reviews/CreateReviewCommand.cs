namespace DriveTrack.Application.Reviews;

// No author field: the author comes from the access guard, so it can't be forged.
public sealed record CreateReviewCommand(int DeliveryId, int Rating, string? Text)
{
    // Validators judge the trimmed text, or a full-length comment with a trailing newline is refused.
    internal CreateReviewCommand Trimmed() => this with { Text = Text?.Trim() };
}
