using System.Globalization;
using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Reviews;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// Right role, wrong owner. Owner-comparing guards refuse with AUTH_FORBIDDEN; scope-narrowing
/// guards answer COMMON_NOT_FOUND, the same as a row that never existed. Nothing here writes.
/// </summary>
public class OwnershipBoundaryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Another_driver_cannot_move_the_parcel_they_are_not_carrying()
    {
        // Read back: a 403 answered after the write would look identical on the wire.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await StatusAsync(world, cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   world.Client,
                   world.DriverB.Token,
                   world.DeliveryId,
                   DeliveryStatus.Failed,
                   cancellationToken,
                   "не моє"))
        {
            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        Assert.Equal(before, await StatusAsync(world, cancellationToken));
    }

    [Fact]
    public async Task Another_driver_cannot_capture_the_proof_of_a_parcel_they_are_not_carrying()
    {
        // Asserts the code: a duplicate capture would also be refused, but as PROOF_ALREADY_CAPTURED.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await ProofAsync(world, cancellationToken);

        using (var response = await ProofApi.CaptureAsync(
                   world.Client,
                   world.DriverB.Token,
                   world.DeliveryId,
                   cancellationToken,
                   signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        Assert.Equal(before, await ProofAsync(world, cancellationToken));
    }

    [Fact]
    public async Task Another_driver_is_told_the_parcel_does_not_exist_rather_than_refused()
    {
        // 404, not 403, on purpose: the weaker answer discloses nothing about the row's existence.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await TimelineCountAsync(world, cancellationToken);

        using (var timeline = await DeliveryApi.TimelineAsync(
                   world.Client, world.DriverB.Token, world.DeliveryId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                timeline, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var note = await DeliveryApi.AddNoteAsync(
                   world.Client, world.DriverB.Token, world.DeliveryId, "не моє", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                note, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var proof = await ProofApi.ReadAsync(
                   world.Client, world.DriverB.Token, world.DeliveryId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                proof, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        Assert.Equal(before, await TimelineCountAsync(world, cancellationToken));
    }

    [Fact]
    public async Task Another_client_reaches_neither_the_delivery_nor_its_proof()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        using (var mine = await FleetApi.SendAsync(
                   world.Client,
                   HttpMethod.Get,
                   "/api/deliveries/mine",
                   world.ClientB.Token,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);

            var rows = (await FleetApi.ItemsAsync(mine, cancellationToken)).EnumerateArray().ToArray();

            Assert.DoesNotContain(rows, row => row.GetProperty("id").GetInt32() == world.DeliveryId);
        }

        using var proof = await ProofApi.ReadAsync(
            world.Client, world.ClientB.Token, world.DeliveryId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            proof, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
    }

    [Fact]
    public async Task The_owning_client_does_reach_their_own_delivery_and_its_proof()
    {
        // The list is narrowed, not refused, so this read proves it is not simply empty for everybody.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        using (var mine = await FleetApi.SendAsync(
                   world.Client,
                   HttpMethod.Get,
                   "/api/deliveries/mine",
                   world.ClientA.Token,
                   body: null,
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);

            var rows = (await FleetApi.ItemsAsync(mine, cancellationToken)).EnumerateArray().ToArray();

            Assert.Contains(rows, row => row.GetProperty("id").GetInt32() == world.DeliveryId);
        }

        using var proof = await ProofApi.ReadAsync(
            world.Client, world.ClientA.Token, world.DeliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, proof.StatusCode);
    }

    [Fact]
    public async Task A_stranger_cannot_fetch_the_signature_bytes_of_a_parcel_that_is_not_theirs()
    {
        // The endpoint matrix only reaches this route at a missing id; this hits the real asset.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        // The owner first, so the refusals below are a decision rather than a broken route.
        using (var owner = await ProofApi.AssetAsync(
                   world.Client, world.ProofAssetId, cancellationToken, token: world.ClientA.Token))
        {
            Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
            Assert.Equal(ProofApi.Png, await owner.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        foreach (var stranger in new[] { world.ClientB.Token, world.DriverB.Token })
        {
            using var response = await ProofApi.AssetAsync(
                world.Client, world.ProofAssetId, cancellationToken, token: stranger);

            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }
    }

    [Fact]
    public async Task Another_user_cannot_read_or_change_an_account_that_is_not_theirs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var account = "/api/users/" + world.ClientAUserId.ToString(CultureInfo.InvariantCulture);

        var attempts = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, account, null),
            (HttpMethod.Post, account + "/password", new
            {
                currentPassword = FleetApi.Password,
                newPassword = "Intruder-Passw0rd",
                newPasswordConfirmation = "Intruder-Passw0rd",
            }),
            (HttpMethod.Post, account + "/email", new { email = FleetApi.UniqueEmail() }),
        };

        foreach (var (method, path, body) in attempts)
        {
            using var response = await FleetApi.SendAsync(
                world.Client, method, path, world.ClientB.Token, body, cancellationToken);

            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        // Client A can still sign in, so neither the password nor the email changed.
        await FleetApi.SignInAsync(
            world.Client, world.ClientA.Email, FleetApi.Password, cancellationToken);
    }

    [Fact]
    public async Task Another_driver_cannot_read_or_change_a_shift_that_is_not_theirs()
    {
        // RequireShiftOwner refuses rather than narrows, so even the read is a 403.
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await ShiftAsync(world, cancellationToken);

        using (var read = await ShiftApi.GetAsync(
                   world.Client, world.DriverB.Token, world.ShiftId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                read, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var edit = await ShiftApi.EditAsync(
                   world.Client,
                   world.DriverB.Token,
                   world.ShiftId,
                   cancellationToken,
                   startedAt: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)))
        {
            await FleetApi.AssertFailureAsync(
                edit, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var ended = await ShiftApi.EndAsync(
                   world.Client, world.DriverB.Token, world.DriverA.DriverId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                ended, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var deleted = await ShiftApi.DeleteAsync(
                   world.Client, world.DriverB.Token, world.ShiftId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                deleted, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        Assert.Equal(before, await ShiftAsync(world, cancellationToken));
    }

    [Fact]
    public async Task Another_client_cannot_edit_or_delete_a_review_they_did_not_write()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);

        var before = await ReviewAsync(world, cancellationToken);

        using (var edited = await ReviewApi.EditAsync(
                   world.Client, world.ClientB.Token, world.ReviewId, 1, "підроблено", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                edited, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var deleted = await ReviewApi.DeleteAsync(
                   world.Client, world.ClientB.Token, world.ReviewId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                deleted, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        Assert.Equal(before, await ReviewAsync(world, cancellationToken));
    }

    private static Task<string?> StatusAsync(AuthorizationWorld world, CancellationToken cancellationToken) =>
        DeliveryApi.StatusAsync(world.Client, world.DispatcherToken, world.DeliveryId, cancellationToken);

    private static Task<long> TimelineCountAsync(
        AuthorizationWorld world,
        CancellationToken cancellationToken) =>
        AdministrationApi.CountAsync(
            world.Factory,
            "timeline_entries",
            "delivery_id = " + world.DeliveryId.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

    private static async Task<string> ShiftAsync(
        AuthorizationWorld world,
        CancellationToken cancellationToken)
    {
        using var response = await ShiftApi.GetAsync(
            world.Client, world.DispatcherToken, world.ShiftId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetRawText();
    }

    private static async Task<string> ProofAsync(
        AuthorizationWorld world,
        CancellationToken cancellationToken)
    {
        using var response = await ProofApi.ReadAsync(
            world.Client, world.DispatcherToken, world.DeliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetRawText();
    }

    private static async Task<string> ReviewAsync(
        AuthorizationWorld world,
        CancellationToken cancellationToken)
    {
        using var response = await ReviewApi.ListAsync(
            world.Client, world.AdminToken, cancellationToken);

        var rows = await ReviewApi.RowsAsync(response, cancellationToken);

        return rows
            .Single(row => row.GetProperty("id").GetInt32() == world.ReviewId)
            .GetRawText();
    }
}
