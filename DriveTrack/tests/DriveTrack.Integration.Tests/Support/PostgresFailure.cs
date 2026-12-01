using Npgsql;

namespace DriveTrack.Integration.Tests.Support;

internal static class PostgresFailure
{
    public static async Task<PostgresException> CapturedAsync(Func<Task> write)
    {
        var thrown = await Assert.ThrowsAnyAsync<Exception>(write);

        for (Exception? current = thrown; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        throw new InvalidOperationException(
            $"Expected a PostgresException somewhere in the chain, but got: {thrown}");
    }

    public static async Task RejectedByAsync(
        Func<Task> write,
        string sqlState,
        string constraintName)
    {
        var failure = await CapturedAsync(write);

        Assert.Equal(sqlState, failure.SqlState);
        Assert.Equal(constraintName, failure.ConstraintName);
    }
}
