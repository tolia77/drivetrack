namespace DriveTrack.Web.Components.Shared.Screens;

// Up to seven pages are all shown; beyond that the first, the last and the current page with one
// neighbour each, widened to three pages near an end, with null marking each gap.
// Nine pages at page 1: 1 2 3 … 9; at page 5: 1 … 4 5 6 … 9.
public static class PageWindow
{
    public const int AllShownUpTo = 7;

    public static IReadOnlyList<int?> For(int current, int pageCount)
    {
        if (pageCount <= 0)
        {
            return [];
        }

        if (pageCount <= AllShownUpTo)
        {
            return [.. Enumerable.Range(1, pageCount).Select(page => (int?)page)];
        }

        var page = Math.Clamp(current, 1, pageCount);

        var shown = new SortedSet<int> { 1, pageCount, page - 1, page, page + 1 };

        // Near either end the three pages at that end, so page 1 reads 1 2 3 … rather than 1 2 …,
        // and the last page reads … 7 8 9 rather than … 8 9.
        if (page <= 2)
        {
            shown.UnionWith([1, 2, 3]);
        }

        if (page >= pageCount - 1)
        {
            shown.UnionWith([pageCount - 2, pageCount - 1, pageCount]);
        }

        shown.RemoveWhere(candidate => candidate < 1 || candidate > pageCount);

        var pages = new List<int?>(shown.Count * 2);
        var previous = 0;

        foreach (var number in shown)
        {
            if (previous != 0 && number - previous > 1)
            {
                pages.Add(null);
            }

            pages.Add(number);
            previous = number;
        }

        return pages;
    }

    public static int Count(int total, int pageSize) =>
        total <= 0 || pageSize <= 0 ? 0 : (total + pageSize - 1) / pageSize;
}
