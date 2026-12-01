namespace DriveTrack.Application.Common.Paging;

// Total counts the filtered, access-scoped set before OFFSET/LIMIT.
public sealed record Paged<T>(IReadOnlyList<T> Items, int Total, int Offset, int Limit)
{
    public Paged<TResult> Map<TResult>(Func<T, TResult> map)
    {
        ArgumentNullException.ThrowIfNull(map);

        return new Paged<TResult>([.. Items.Select(map)], Total, Offset, Limit);
    }
}
