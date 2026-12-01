using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;

namespace DriveTrack.Integration.Tests.Support;

internal static class TestPage
{
    public static Paged<T> Of<T>(IReadOnlyList<T> rows, int offset, int limit)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return new Paged<T>([.. rows.Skip(offset).Take(limit)], rows.Count, offset, limit);
    }

    public static Paged<T> All<T>(IReadOnlyList<T> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return new Paged<T>(rows, rows.Count, 0, Math.Max(rows.Count, 1));
    }
}
