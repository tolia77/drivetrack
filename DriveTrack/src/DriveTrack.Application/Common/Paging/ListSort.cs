namespace DriveTrack.Application.Common.Paging;

// Matches enum member names only, case-insensitively. Enum.TryParse is avoided because it also
// accepts numbers, including ones that name no member.
public static class ListSort
{
    public static bool IsKnown<TColumn>(string? value)
        where TColumn : struct, Enum =>
        string.IsNullOrWhiteSpace(value) || TryParse<TColumn>(value, out _);

    public static TColumn? Parse<TColumn>(string? value)
        where TColumn : struct, Enum =>
        TryParse<TColumn>(value, out var column) ? column : null;

    private static bool TryParse<TColumn>(string? value, out TColumn column)
        where TColumn : struct, Enum
    {
        column = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var name = Array.Find(
            Enum.GetNames<TColumn>(),
            candidate => string.Equals(candidate, value.Trim(), StringComparison.OrdinalIgnoreCase));

        if (name is null)
        {
            return false;
        }

        column = Enum.Parse<TColumn>(name);

        return true;
    }
}
