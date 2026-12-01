using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// Envelope backstop for /api: exceptions outside the action pipeline and bodiless error statuses
/// (e.g. unmatched routes). The single catch site for typed failures; nothing else reshapes them.
/// </summary>
internal sealed class ApiEnvelopeMiddleware(RequestDelegate next, ILogger<ApiEnvelopeMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (DriveTrackException exception)
        {
            // The exception message holds detail the envelope never shows the client.
            logger.LogWarning(
                exception,
                "Request {Method} {Path} failed with {ErrorCode}.",
                context.Request.Method,
                context.Request.Path,
                exception.Code);

            if (await AbortIfResponseStarted(context, exception))
            {
                return;
            }

            var fieldErrors = exception is ValidationException validation
                ? validation.FieldErrors
                : null;

            await EnvelopeWriter.WriteAsync(context, exception.Code, fieldErrors);

            return;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Request {Method} {Path} failed unexpectedly.",
                context.Request.Method,
                context.Request.Path);

            if (await AbortIfResponseStarted(context, exception))
            {
                return;
            }

            await EnvelopeWriter.WriteAsync(context, ErrorCode.COMMON_UNEXPECTED_ERROR);

            return;
        }

        await BackstopAsync(context);
    }

    // A response that already has a body or content type belongs to someone else; leave it.
    private static async Task BackstopAsync(HttpContext context)
    {
        if (context.Response.HasStarted
            || context.Response.StatusCode < StatusCodes.Status400BadRequest
            || context.Response.ContentType is not null
            || context.Response.ContentLength is > 0)
        {
            return;
        }

        await EnvelopeWriter.WriteAsync(
            context,
            context.Response.StatusCode,
            ErrorContract.DefaultCodeFor(context.Response.StatusCode));
    }

    // Too late for an envelope; log and end rather than rethrow and drop the connection silently.
    private async Task<bool> AbortIfResponseStarted(HttpContext context, Exception exception)
    {
        if (!context.Response.HasStarted)
        {
            return false;
        }

        logger.LogError(
            exception,
            "Cannot write the error envelope for {Method} {Path}: the response had already started.",
            context.Request.Method,
            context.Request.Path);

        await context.Response.CompleteAsync();

        return true;
    }
}
