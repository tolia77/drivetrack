using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using Microsoft.AspNetCore.Http;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// Challenge/forbid writers; the cookie default is a 302 to HTML, which the backstop never sees.
/// The cookie scheme must branch on <c>MachineSurface.WantsEnvelope</c> so Blazor pages still redirect.
/// </summary>
internal static class EnvelopeAuthenticationEvents
{
    public static Task WriteChallengeAsync(HttpContext context) =>
        EnvelopeWriter.WriteAsync(context, ErrorCode.AUTH_UNAUTHENTICATED);

    public static Task WriteForbiddenAsync(HttpContext context) =>
        EnvelopeWriter.WriteAsync(context, ErrorCode.AUTH_FORBIDDEN);
}
