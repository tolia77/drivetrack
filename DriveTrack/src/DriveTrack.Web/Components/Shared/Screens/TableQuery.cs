using System.Globalization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Web.Components.Shared.DesignSystem;
using Microsoft.AspNetCore.Components;

namespace DriveTrack.Web.Components.Shared.Screens;

// Values are read as text, not typed [SupplyParameterFromQuery]: the framework throws on an
// unconvertible value, and a hand-edited ?page=abc must fall back instead. Defaults are left out of
// the address.
internal static class TableQuery
{
    public const int DefaultPageSize = 10;

    public static readonly IReadOnlyList<int> PageSizes = [10, 25, 50, 100];

    public const string PageName = "page";

    public const string SizeName = "size";

    public const string SortName = "sort";

    public const string DescendingName = "desc";

    public const string SearchName = "q";

    // Low enough that the implied offset cannot overflow at the largest page size.
    private const int MaximumPage = 1_000_000;

    public static int Page(string? raw) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var page)
            && page is >= 1 and <= MaximumPage
            ? page
            : 1;

    public static int Size(string? raw) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            && PageSizes.Contains(size)
            ? size
            : DefaultPageSize;

    public static int Offset(int page, int size) => (Math.Max(page, 1) - 1) * size;

    public static int PageOf(int offset, int size) => size <= 0 ? 1 : (offset / size) + 1;

    // A column this screen draws no heading for is refused too.
    public static TColumn Sort<TColumn>(string? raw, TColumn fallback, IReadOnlyCollection<TColumn> offered)
        where TColumn : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(offered);

        return ListSort.Parse<TColumn>(raw) is { } column && offered.Contains(column) ? column : fallback;
    }

    public static bool Direction(string? raw, bool fallback)
    {
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fallback;
    }

    public static string? DirectionValue(bool descending, bool fallback) =>
        descending == fallback ? null : descending ? "true" : "false";

    public static bool Flag(string? raw) =>
        string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
        || string.Equals(raw, "1", StringComparison.Ordinal);

    // Not trimmed: the box is filled back from this, and trimming would move the caret mid-typing.
    public static string? Text(string? raw) => string.IsNullOrWhiteSpace(raw) ? null : raw;

    public static DateOnly? Date(string? raw) =>
        DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    public static TEnum? Member<TEnum>(string? raw)
        where TEnum : struct, Enum =>
        ListSort.Parse<TEnum>(raw);

    public static string? PageValue(int page) =>
        page <= 1 ? null : page.ToString(CultureInfo.InvariantCulture);

    public static string? SizeValue(int size) =>
        size == DefaultPageSize ? null : size.ToString(CultureInfo.InvariantCulture);

    public static string? SortValue<TColumn>(TColumn column, TColumn fallback)
        where TColumn : struct, Enum =>
        EqualityComparer<TColumn>.Default.Equals(column, fallback) ? null : column.ToString();

    public static string? FlagValue(bool on) => on ? "true" : null;

    public static string? DateValue(DateOnly? day) =>
        day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static int? FallbackPage<T>(Paged<T> page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (page.Items.Count > 0 || page.Total == 0 || page.Offset == 0)
        {
            return null;
        }

        return Math.Max(PageWindow.Count(page.Total, page.Limit), 1);
    }

    public static void Navigate(
        NavigationManager navigation,
        IReadOnlyDictionary<string, object?> parameters,
        bool replace)
    {
        ArgumentNullException.ThrowIfNull(navigation);

        navigation.NavigateTo(navigation.GetUriWithQueryParameters(parameters), replace: replace);
    }
}

// Recognises the table's own address writes when they come back, so a late echo cannot put older
// search text back under the reader's fingers. Only views it did not write (Back, links) are adopted.
internal sealed class TableView<TView>
    where TView : class
{
    private readonly List<TView> _written = [];

    public TView? Current { get; private set; }

    public bool Arrived(TView fromAddress)
    {
        ArgumentNullException.ThrowIfNull(fromAddress);

        var index = _written.IndexOf(fromAddress);

        if (index >= 0)
        {
            _written.RemoveRange(0, index + 1);

            return false;
        }

        if (Equals(fromAddress, Current))
        {
            return false;
        }

        Current = fromAddress;

        return true;
    }

    public void Moved(TView next)
    {
        ArgumentNullException.ThrowIfNull(next);

        Current = next;
        _written.Add(next);
    }
}

// aria-sort values are platform tokens a browser localizes, so they take no resource key.
internal static class SortHeading
{
    public static string State(bool sorted, bool descending)
    {
        if (!sorted)
        {
            return "none";
        }

        return descending ? "descending" : "ascending";
    }

    public static IconName Glyph(bool sorted, bool descending)
    {
        if (!sorted)
        {
            return IconName.Sort;
        }

        return descending ? IconName.SortDescending : IconName.SortAscending;
    }
}
