using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Web.Resources;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// Resolves services from RequestServices because authentication handler events have no injection
/// point. Messages come only from the localized catalogue, never from an exception.
/// </summary>
internal static class EnvelopeWriter
{
    public static ApiResponse Build(
        HttpContext context,
        ErrorCode code,
        IReadOnlyList<FieldError>? fieldErrors = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var localizer = context.RequestServices.GetRequiredService<IStringLocalizer<ErrorMessages>>();

        return ApiResponse.Failure(
            code,
            localizer[code.ToString()].Value,
            BuildFields(localizer, fieldErrors, SerializerOptions(context).PropertyNamingPolicy));
    }

    public static Task WriteAsync(
        HttpContext context,
        ErrorCode code,
        IReadOnlyList<FieldError>? fieldErrors = null) =>
        WriteAsync(context, ErrorContract.StatusFor(code), code, fieldErrors);

    public static async Task WriteAsync(
        HttpContext context,
        int statusCode,
        ErrorCode code,
        IReadOnlyList<FieldError>? fieldErrors = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Response.HasStarted)
        {
            // Everything below throws on a started response.
            return;
        }

        var envelope = Build(context, code, fieldErrors);

        // Drop stale headers (e.g. Content-Length) from a partial body. Clear also resets the status,
        // so it must come first.
        context.Response.Clear();

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            envelope,
            SerializerOptions(context),
            context.RequestAborted);
    }

    private static JsonSerializerOptions SerializerOptions(HttpContext context) =>
        context.RequestServices
            .GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>()
            .Value
            .JsonSerializerOptions;

    // Keys go through the serializer's naming policy so they match the names the client sent.
    private static IReadOnlyDictionary<string, string[]>? BuildFields(
        IStringLocalizer localizer,
        IReadOnlyList<FieldError>? fieldErrors,
        JsonNamingPolicy? namingPolicy)
    {
        if (fieldErrors is null || fieldErrors.Count == 0)
        {
            return null;
        }

        var fallback = localizer[nameof(ErrorCode.COMMON_VALIDATION_FAILED)].Value;

        return fieldErrors
            .GroupBy(field => WireName(field.Field, namingPolicy), StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(field => Localize(localizer, field.MessageKey, fallback)).ToArray(),
                StringComparer.Ordinal);
    }

    // Per dotted segment: nested failures arrive as Address.City.
    private static string WireName(string field, JsonNamingPolicy? namingPolicy) =>
        namingPolicy is null
            ? field
            : string.Join('.', field.Split('.').Select(namingPolicy.ConvertName));

    private static string Localize(IStringLocalizer localizer, string messageKey, string fallback)
    {
        var localized = localizer[messageKey];

        return localized.ResourceNotFound ? fallback : localized.Value;
    }
}
