using System.Globalization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Web.Components.Shared.Display;

// Role predicates decide what the screen draws, never what a caller may do: IAccessGuard decides that.
internal static class ReviewViews
{
    public const string NoRatingClass = "dt-rating dt-rating--unrated";

    public static string ClassFor(RatingBand band) => band switch
    {
        RatingBand.Favourable => "dt-rating dt-rating--favourable",
        RatingBand.Neutral => "dt-rating dt-rating--neutral",
        RatingBand.Unfavourable => "dt-rating dt-rating--unfavourable",
        _ => throw new ArgumentOutOfRangeException(
            nameof(band),
            band,
            "No rating class is defined for this band."),
    };

    // The rating as displayed (one decimal). Band and class are judged on this, so a displayed "4" is
    // never coloured as the 3.96 behind it.
    public static double Rounded(double rating) =>
        Math.Round(rating, 1, MidpointRounding.AwayFromZero);

    public static string ClassFor(double rating) => ClassFor(RatingScale.Band(Rounded(rating)));

    public static string Format(double rating) =>
        Rounded(rating).ToString("0.#", CultureInfo.CurrentCulture);

    public static bool Authors(UserRole role) => role == UserRole.Client;

    public static bool ReadsEveryReview(UserRole role) =>
        role is UserRole.Dispatcher or UserRole.Admin;

    public static bool Moderates(UserRole role) => role == UserRole.Admin;
}
