using System.Globalization;
using Microsoft.AspNetCore.Components;

namespace DriveTrack.Web.Components.Shared.DesignSystem;

internal static class DtSelectBinding
{
    // An empty option means absence, but only for types that can hold null: on a non-nullable type
    // the default (0 or an enum's zero) would record a choice nobody made. BindConverter refuses ""
    // for int? rather than reading it as null. An unparseable value keeps the old one.
    internal static bool TryRead<TValue>(string? text, out TValue? value)
    {
        if (string.IsNullOrEmpty(text))
        {
            value = default;

            // True only for nullable and reference types, without a type constraint.
            return default(TValue) is null;
        }

        if (BindConverter.TryConvertTo<TValue>(text, CultureInfo.CurrentCulture, out var parsed))
        {
            value = parsed;

            return true;
        }

        value = default;

        return false;
    }
}
