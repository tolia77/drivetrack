using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// Proof assets live outside /api because /api is bearer-only and the Blazor circuit's &lt;img&gt;
/// requests carry only a cookie.
/// </summary>
internal static class MachineSurface
{
    public const string ApiPrefix = "/api";

    public const string ProofAssetPrefix = "/proof-assets";

    // Asset successes are raw bytes, but failures must be JSON, never a 200 sign-in page.
    public static bool WantsEnvelope(PathString path) =>
        path.StartsWithSegments(ApiPrefix) || path.StartsWithSegments(ProofAssetPrefix);

    // /api is always bearer; the asset route serves browsers (cookie) and clients (header) alike.
    public static bool PrefersBearer(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Path.StartsWithSegments(ApiPrefix))
        {
            return true;
        }

        return request.Path.StartsWithSegments(ProofAssetPrefix)
            && request.Headers.TryGetValue(HeaderNames.Authorization, out var authorization)
            && authorization.Any(value =>
                value?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true);
    }
}
