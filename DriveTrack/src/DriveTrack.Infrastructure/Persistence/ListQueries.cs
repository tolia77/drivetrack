using System.Linq.Expressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence;

internal static class ListQueries
{
    public const string EscapeCharacter = "\\";

    public static IOrderedQueryable<T> SortBy<T, TKey>(
        this IQueryable<T> rows,
        Expression<Func<T, TKey>> key,
        bool descending) =>
        descending ? rows.OrderByDescending(key) : rows.OrderBy(key);

    public static IOrderedQueryable<T> ThenSortBy<T, TKey>(
        this IOrderedQueryable<T> rows,
        Expression<Func<T, TKey>> key,
        bool descending) =>
        descending ? rows.ThenByDescending(key) : rows.ThenBy(key);

    /// <summary>Nulls last in both directions; PostgreSQL alone would put them first when descending.</summary>
    public static IOrderedQueryable<T> SortNullsLastBy<T, TKey>(
        this IQueryable<T> rows,
        Expression<Func<T, TKey>> key,
        bool descending)
    {
        var isNull = Expression.Lambda<Func<T, bool>>(
            Expression.Equal(key.Body, Expression.Constant(null, key.Body.Type)),
            key.Parameters);

        return rows.OrderBy(isNull).ThenSortBy(key, descending);
    }

    /// <summary>Escapes <c>%</c>, <c>_</c> and the escape character so a user's input matches literally.</summary>
    public static string Contains(string term)
    {
        ArgumentNullException.ThrowIfNull(term);

        var escaped = term.Trim()
            .Replace(EscapeCharacter, EscapeCharacter + EscapeCharacter, StringComparison.Ordinal)
            .Replace("%", EscapeCharacter + "%", StringComparison.Ordinal)
            .Replace("_", EscapeCharacter + "_", StringComparison.Ordinal);

        return "%" + escaped + "%";
    }

    public static string? Term(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Enums are stored as names, so this orders by declaration position via a CASE, not alphabetically.</summary>
    public static Expression<Func<T, int>> Rank<T, TEnum>(Expression<Func<T, TEnum>> column)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(column);

        var values = Enum.GetValues<TEnum>();
        Expression ranked = Expression.Constant(values.Length);

        for (var index = values.Length - 1; index >= 0; index--)
        {
            ranked = Expression.Condition(
                Expression.Equal(column.Body, Expression.Constant(values[index])),
                Expression.Constant(index),
                ranked);
        }

        return Expression.Lambda<Func<T, int>>(ranked, column.Parameters);
    }

    /// <summary>An offset past the end answers an empty page with the true total, so a screen can step back.</summary>
    public static async Task<Paged<T>> ToPageAsync<T>(
        this IQueryable<T> filtered,
        Func<IQueryable<T>, IOrderedQueryable<T>> order,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);

        var total = await filtered.CountAsync(cancellationToken);

        if (total == 0 || offset >= total)
        {
            return new Paged<T>([], total, offset, limit);
        }

        var rows = await order(filtered)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return new Paged<T>(rows, total, offset, limit);
    }
}
