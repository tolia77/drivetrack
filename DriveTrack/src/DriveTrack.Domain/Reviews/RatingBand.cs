namespace DriveTrack.Domain.Reviews;

/// <summary>A band rather than a colour, so the "four and above is good" rule never lives in markup.</summary>
public enum RatingBand
{
    Favourable,

    Neutral,

    Unfavourable,
}

/// <summary>Minimum and Maximum restate <c>CK_Reviews_Rating</c>, which remains the authority.</summary>
public static class RatingScale
{
    public const int Minimum = 1;

    public const int Maximum = 5;

    /// <summary>Top of the scale, so the form never starts a thankful client on a complaint.</summary>
    public const int Default = 5;

    public const double FavourableFrom = 4;

    public const double NeutralFrom = 3;

    /// <summary>Takes a double so averages are judged without rounding (3.9 is not a 4).</summary>
    public static RatingBand Band(double rating)
    {
        if (rating >= FavourableFrom)
        {
            return RatingBand.Favourable;
        }

        if (rating >= NeutralFrom)
        {
            return RatingBand.Neutral;
        }

        // Out-of-range values fall here too: banding does not enforce the bounds.
        return RatingBand.Unfavourable;
    }
}
