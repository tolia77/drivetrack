using System.Globalization;
using System.Net;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Authorization;

public class EndpointBoundaryTests(PostgresFixture postgres)
{
    public static TheoryData<string> Guarded
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var row in EndpointMatrix.Rows.Where(row => !row.IsPublic))
            {
                data.Add(row.Key);
            }

            return data;
        }
    }

    public static TheoryData<string, string> Refusals
    {
        get
        {
            var data = new TheoryData<string, string>();

            foreach (var row in EndpointMatrix.Rows)
            {
                foreach (var role in row.Refused)
                {
                    data.Add(row.Key, role.ToString());
                }
            }

            return data;
        }
    }

    public static TheoryData<string> Probes => Guarded;

    [Theory]
    [MemberData(nameof(Guarded))]
    public async Task An_anonymous_caller_is_refused_through_the_envelope(string key)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);
        var row = EndpointMatrix.Resolve(key);

        using var request = row.Request(world);
        using var response = await world.SendAsync(request, token: null, cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.Unauthorized,
            ErrorCode.AUTH_UNAUTHENTICATED,
            cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_role_outside_the_allowed_set_is_refused_through_the_envelope(
        string key,
        string role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);
        var row = EndpointMatrix.Resolve(key);

        using var request = row.Request(world);
        using var response = await world.SendAsync(
            request, world.TokenFor(Enum.Parse<UserRole>(role)), cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.Forbidden,
            ErrorCode.AUTH_FORBIDDEN,
            cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public async Task Every_allowed_caller_reaches_past_the_guard(string key)
    {
        // Every allowed role, not just one: otherwise a role in neither set could start failing unnoticed.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);
        var row = EndpointMatrix.Resolve(key);

        Assert.False(
            row.Allowed.Count == 0,
            $"{row.Key} names no allowed role at all, so nothing here proves the route is reachable "
                + "by anybody - which is exactly how a route that refuses everyone passes a sweep "
                + "about refusals.");

        foreach (var role in EndpointMatrix.Roles.Where(row.Allowed.Contains))
        {
            using var request = row.Request(world);
            using var response = await world.SendAsync(
                request, world.TokenFor(role), cancellationToken);

            Assert.False(
                response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{row.Key} refused {role}, which the matrix says is allowed to use it "
                    + $"(status {(int)response.StatusCode}).");

            // A 500 is not a pass: the probe must reach past the guard, not into a fault.
            Assert.True(
                (int)response.StatusCode < 500,
                $"{row.Key} answered {role} with status {(int)response.StatusCode}, so what the "
                    + "probe reached was a failure rather than the guard.");
        }
    }

    [Fact]
    public async Task The_two_public_routes_answer_an_anonymous_caller_about_what_they_sent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        foreach (var row in EndpointMatrix.Rows.Where(candidate => candidate.IsPublic))
        {
            using var request = row.Request(world);
            using var response = await world.SendAsync(request, token: null, cancellationToken);

            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }
    }

    [Fact]
    public async Task Replaying_every_refusal_inserts_and_deletes_no_row_in_any_table()
    {
        // COUNT(*) cannot see updates; OwnershipBoundaryTests reads content back for that half.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await world.RowCountsAsync(cancellationToken);

        Assert.NotEmpty(before);

        foreach (var row in EndpointMatrix.Rows.Where(candidate => !candidate.IsPublic))
        {
            using (var anonymous = row.Request(world))
            {
                using var refused = await world.SendAsync(anonymous, token: null, cancellationToken);

                Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            }

            foreach (var role in row.Refused)
            {
                using var request = row.Request(world);
                using var response = await world.SendAsync(
                    request, world.TokenFor(role), cancellationToken);

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        }

        var after = await world.RowCountsAsync(cancellationToken);

        // Over the union of both snapshots, so a table that appeared in between is compared too.
        var changed = before.Keys
            .Union(after.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Where(table => Count(before, table) != Count(after, table))
            .Select(table => table
                + ": " + Count(before, table)
                + " -> " + Count(after, table))
            .ToArray();

        Assert.Empty(changed);
    }

    private static string Count(IReadOnlyDictionary<string, long> snapshot, string table) =>
        snapshot.TryGetValue(table, out var count)
            ? count.ToString(CultureInfo.InvariantCulture)
            : "absent";
}
