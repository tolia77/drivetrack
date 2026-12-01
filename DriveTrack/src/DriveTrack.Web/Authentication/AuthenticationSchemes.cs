namespace DriveTrack.Web.Authentication;

// Sign-in and sign-out must name Cookie explicitly: the default (Selector) only forwards by path.
internal static class AuthenticationSchemes
{
    public const string Selector = "DriveTrack";

    public const string Cookie = "DriveTrack.Cookie";
}
