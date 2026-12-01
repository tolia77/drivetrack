namespace DriveTrack.Web.Components.Routing;

// A signed-in caller who is refused must not be told to sign in again.
internal static class AuthFailureRoute
{
    public static string For(bool isAuthenticated) => isAuthenticated ? "/access-denied" : "/sign-in";
}
