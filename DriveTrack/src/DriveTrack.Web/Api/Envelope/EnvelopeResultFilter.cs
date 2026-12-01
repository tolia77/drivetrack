using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// Only a result filter sees the action's return value, so the success shape lives here; the rest
/// belongs to <see cref="ApiEnvelopeMiddleware"/>.
/// </summary>
internal sealed class EnvelopeResultFilter : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(
        ResultExecutingContext context,
        ResultExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        context.Result = Wrap(context.HttpContext, context.Result);

        await next();
    }

    private static IActionResult Wrap(HttpContext httpContext, IActionResult result) => result switch
    {
        // Already an envelope; re-wrapping would nest one inside another.
        ObjectResult { Value: ApiResponse } => result,
        JsonResult { Value: ApiResponse } => result,

        // 204, 205 and 304 forbid a body.
        ObjectResult { StatusCode: int objectStatus } when CannotCarryABody(objectStatus) => result,
        StatusCodeResult { StatusCode: var bodilessStatus } when CannotCarryABody(bodilessStatus) => result,

        // Mutated in place so derived results (e.g. CreatedAtActionResult) keep their Location header.
        ObjectResult objectResult => EnvelopeInPlace(httpContext, objectResult),

        // JsonResult is not an ObjectResult.
        JsonResult jsonResult => Envelope(
            httpContext,
            jsonResult.StatusCode ?? StatusCodes.Status200OK,
            jsonResult.Value),

        StatusCodeResult statusCodeResult => Envelope(
            httpContext,
            statusCodeResult.StatusCode,
            value: null),

        EmptyResult => Envelope(httpContext, StatusCodes.Status200OK, value: null),

        // Non-JSON results (files, redirects, ContentResult, Challenge/Forbid) are deliberately untouched.
        _ => result,
    };

    private static bool CannotCarryABody(int statusCode) =>
        statusCode is StatusCodes.Status204NoContent
            or StatusCodes.Status205ResetContent
            or StatusCodes.Status304NotModified;

    private static ObjectResult EnvelopeInPlace(HttpContext httpContext, ObjectResult objectResult)
    {
        var statusCode = objectResult.StatusCode ?? StatusCodes.Status200OK;
        objectResult.Value = Build(httpContext, statusCode, objectResult.Value);
        objectResult.StatusCode = statusCode;
        objectResult.DeclaredType = typeof(ApiResponse);

        // ProblemDetails arrives pinned to application/problem+json, which no longer fits the body.
        objectResult.ContentTypes.Clear();
        objectResult.Formatters.Clear();
        return objectResult;
    }

    // At 400+ the action's value is dropped: it is untranslated and must not reach the client.
    private static ObjectResult Envelope(HttpContext httpContext, int statusCode, object? value) =>
        new(Build(httpContext, statusCode, value))
        {
            StatusCode = statusCode,
            DeclaredType = typeof(ApiResponse),
        };

    private static ApiResponse Build(HttpContext httpContext, int statusCode, object? value) =>
        statusCode >= StatusCodes.Status400BadRequest
            ? EnvelopeWriter.Build(httpContext, ErrorContract.DefaultCodeFor(statusCode))
            : ApiResponse.Ok(value);
}
