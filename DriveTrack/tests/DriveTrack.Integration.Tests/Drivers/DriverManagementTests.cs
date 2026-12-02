using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Integration.Tests.Drivers;

public class DriverManagementTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Taking_on_a_driver_commits_the_account_the_row_and_the_assignment_together()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var email = FleetApi.UniqueEmail();

        int driverId;
        int userId;

        using (var created = await CreateDriverAsync(client, token, email, vehicleId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

            var data = await FleetApi.DataAsync(created, cancellationToken);

            driverId = data.GetProperty("id").GetInt32();
            userId = data.GetProperty("userId").GetInt32();

            // Driver ids and user ids are different numbers, which is what makes typed ids worth having.
            Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
            Assert.Equal(email, data.GetProperty("email").GetString());
        }

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        Assert.Equal(1, await context.Drivers.CountAsync(row => row.Id == new DriverId(driverId), cancellationToken));
        Assert.Equal(1, await context.Users.CountAsync(row => row.Id == userId, cancellationToken));
        Assert.Equal(
            1,
            await context.Drivers.CountAsync(
                row => row.Id == new DriverId(driverId) && row.VehicleId == vehicleId,
                cancellationToken));

        var signedIn = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(signedIn));
    }

    [Fact]
    public async Task A_second_driver_naming_the_same_vehicle_is_refused_and_leaves_no_orphan_account()
    {
        // The account is created before the assignment is judged, so a refusal must roll back the whole operation.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);

        using (var first = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        var refusedEmail = FleetApi.UniqueEmail();

        using (var second = await CreateDriverAsync(
                   client, token, refusedEmail, vehicleId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                second,
                HttpStatusCode.Conflict,
                ErrorCode.FLEET_VEHICLE_ALREADY_ASSIGNED,
                cancellationToken);
        }

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        var normalized = refusedEmail.ToUpperInvariant();

        Assert.Equal(
            0,
            await context.Users.CountAsync(row => row.NormalizedEmail == normalized, cancellationToken));
        Assert.Equal(
            1,
            await context.Drivers.CountAsync(row => row.VehicleId == vehicleId, cancellationToken));
    }

    [Fact]
    public async Task A_driver_may_hold_no_vehicle()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);

        using var created = await CreateDriverAsync(
            client, token, FleetApi.UniqueEmail(), vehicleId: null, cancellationToken);

        var data = await FleetApi.DataAsync(created, cancellationToken);

        Assert.Equal(JsonValueKind.Null, data.GetProperty("vehicleId").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("vehicleModel").ValueKind);
    }

    [Fact]
    public async Task An_email_another_account_holds_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var email = FleetApi.UniqueEmail();

        using (var first = await CreateDriverAsync(client, token, email, vehicleId: null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using var second = await CreateDriverAsync(client, token, email, vehicleId: null, cancellationToken);

        await FleetApi.AssertFailureAsync(
            second, HttpStatusCode.Conflict, ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, cancellationToken);
    }

    [Fact]
    public async Task A_licence_number_is_stored_normalized_so_the_unique_index_carries_the_rule()
    {
        // Licence numbers are case-insensitive but the unique index is not, so the stored form must be normalized.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var licence = UniqueLicence();

        int driverId;

        using (var created = await CreateDriverAsync(
                   client,
                   token,
                   FleetApi.UniqueEmail(),
                   vehicleId: null,
                   " " + licence.ToLowerInvariant() + " ",
                   cancellationToken))
        {
            var data = await FleetApi.DataAsync(created, cancellationToken);

            driverId = data.GetProperty("id").GetInt32();

            Assert.Equal(licence, data.GetProperty("licenseNumber").GetString());
        }

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        var stored = await context.Drivers
            .Where(row => row.Id == new DriverId(driverId))
            .Select(row => row.LicenseNumber)
            .SingleAsync(cancellationToken);

        Assert.Equal(licence, stored);
    }

    [Fact]
    public async Task A_licence_number_that_differs_only_by_whitespace_or_case_is_refused_and_leaves_no_orphan_account()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var licence = UniqueLicence();

        using (var first = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId: null, licence, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        foreach (var variant in new[] { licence.ToLowerInvariant(), "  " + licence + "  " })
        {
            var refusedEmail = FleetApi.UniqueEmail();

            using (var second = await CreateDriverAsync(
                       client, token, refusedEmail, vehicleId: null, variant, cancellationToken))
            {
                // The pre-check and the index both answer with this code, and the rollback removes the account either
                // way; the weak-password test below is what tells the two apart.
                await FleetApi.AssertFailureAsync(
                    second,
                    HttpStatusCode.Conflict,
                    ErrorCode.FLEET_LICENSE_NUMBER_IN_USE,
                    cancellationToken);
            }

            await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

            var normalized = refusedEmail.ToUpperInvariant();

            Assert.Equal(
                0,
                await context.Users.CountAsync(row => row.NormalizedEmail == normalized, cancellationToken));
        }

        await using (var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(1, await context.Drivers.CountAsync(row => row.LicenseNumber == licence, cancellationToken));
        }
    }

    [Fact]
    public async Task A_taken_licence_number_is_reported_before_the_account_is_judged()
    {
        // A password Identity rejects fails inside account creation, so only a pre-check that runs before it
        // can answer with the licence conflict; the index is never reached.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var licence = UniqueLicence();

        using (var first = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId: null, licence, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/drivers",
            token,
            new
            {
                firstName = "Тарас",
                lastName = "Шевченко",
                email = FleetApi.UniqueEmail(),
                password = "abc",
                licenseNumber = licence.ToLowerInvariant(),
                vehicleId = (int?)null,
            },
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.Conflict,
            ErrorCode.FLEET_LICENSE_NUMBER_IN_USE,
            cancellationToken);
    }

    [Fact]
    public async Task Taking_another_driver_s_licence_number_on_update_is_refused_and_changes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var takenLicence = UniqueLicence();
        var ownLicence = UniqueLicence();

        using (var holder = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId: null, takenLicence, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, holder.StatusCode);
        }

        int otherId;

        using (var other = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId: null, ownLicence, cancellationToken))
        {
            otherId = (await FleetApi.DataAsync(other, cancellationToken)).GetProperty("id").GetInt32();
        }

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{otherId}",
            token,
            new { licenseNumber = takenLicence.ToLowerInvariant() },
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.Conflict,
            ErrorCode.FLEET_LICENSE_NUMBER_IN_USE,
            cancellationToken);

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        Assert.Equal(1, await context.Drivers.CountAsync(row => row.LicenseNumber == takenLicence, cancellationToken));

        var stored = await context.Drivers
            .Where(row => row.Id == new DriverId(otherId))
            .Select(row => row.LicenseNumber)
            .SingleAsync(cancellationToken);

        Assert.Equal(ownLicence, stored);
    }

    [Fact]
    public async Task A_driver_may_keep_its_own_licence_number_in_another_case()
    {
        // The pre-check excludes the driver being edited, so resending its own number is no conflict.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var licence = UniqueLicence();

        int driverId;

        using (var created = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId: null, licence, cancellationToken))
        {
            driverId = (await FleetApi.DataAsync(created, cancellationToken)).GetProperty("id").GetInt32();
        }

        using var updated = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { licenseNumber = licence.ToLowerInvariant() },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var data = await FleetApi.DataAsync(updated, cancellationToken);

        Assert.Equal(licence, data.GetProperty("licenseNumber").GetString());
    }

    [Fact]
    public async Task A_password_below_the_policy_is_refused_naming_the_field()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/drivers",
            token,
            new
            {
                firstName = "Тарас",
                lastName = "Шевченко",
                email = FleetApi.UniqueEmail(),
                password = "abc",
                licenseNumber = "AA123456",
                vehicleId = (int?)null,
            },
            cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        var error = (await FleetApi.ReadAsync(refused, cancellationToken)).GetProperty("error");

        Assert.Equal(nameof(ErrorCode.COMMON_VALIDATION_FAILED), error.GetProperty("code").GetString());
        Assert.True(error.GetProperty("fields").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task An_explicit_null_vehicle_releases_the_assignment_and_the_vehicle_becomes_deletable()
    {
        // A present null vehicleId releases the vehicle; absent leaves it alone.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId, cancellationToken);

        using (var released = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/drivers/{driverId}",
                   token,
                   new { vehicleId = (int?)null },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);

            var data = await FleetApi.DataAsync(released, cancellationToken);

            Assert.Equal(JsonValueKind.Null, data.GetProperty("vehicleId").ValueKind);
        }

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(
                1,
                await context.Drivers.CountAsync(
                    row => row.Id == new DriverId(driverId) && row.VehicleId == null,
                    cancellationToken));
        }

        using (var unassigned = await FleetApi.SendAsync(
                   client, HttpMethod.Get, "/api/vehicles/unassigned", token, body: null, cancellationToken))
        {
            var ids = (await FleetApi.DataAsync(unassigned, cancellationToken))
                .EnumerateArray()
                .Select(row => row.GetProperty("id").GetInt32())
                .ToArray();

            Assert.Contains(vehicleId, ids);
        }

        using var deleted = await FleetApi.SendAsync(
            client, HttpMethod.Delete, $"/api/vehicles/{vehicleId}", token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
    }

    [Fact]
    public async Task Renaming_a_driver_changes_the_account_and_leaves_the_licence_and_assignment_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var email = FleetApi.UniqueEmail();

        int driverId;
        int userId;
        string licenseNumber;

        using (var created = await CreateDriverAsync(client, token, email, vehicleId, cancellationToken))
        {
            var data = await FleetApi.DataAsync(created, cancellationToken);

            driverId = data.GetProperty("id").GetInt32();
            userId = data.GetProperty("userId").GetInt32();
            licenseNumber = data.GetProperty("licenseNumber").GetString()!;
        }

        using (var renamed = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/drivers/{driverId}",
                   token,
                   new { firstName = "Леся", lastName = "Українка" },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

            var data = await FleetApi.DataAsync(renamed, cancellationToken);

            Assert.Equal("Леся", data.GetProperty("firstName").GetString());
            Assert.Equal("Українка", data.GetProperty("lastName").GetString());

            Assert.Equal(licenseNumber, data.GetProperty("licenseNumber").GetString());
            Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
        }

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        Assert.Equal(
            1,
            await context.Users.CountAsync(
                row => row.Id == userId
                    && row.FirstName == "Леся"
                    && row.LastName == "Українка"
                    && row.Email == email,
                cancellationToken));

        var signedIn = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(signedIn));
    }

    [Fact]
    public async Task A_token_issued_before_a_rename_still_authenticates_afterwards()
    {
        // UpdateNameAsync must not call UserManager.UpdateAsync, which rolls the security stamp and would
        // sign out a driver mid-session. Nothing else in the suite would notice that regression.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var email = FleetApi.UniqueEmail();

        int driverId;
        int userId;
        string? licenseNumber;

        using (var created = await CreateDriverAsync(
                   client, dispatcher, email, vehicleId: null, cancellationToken))
        {
            var data = await FleetApi.DataAsync(created, cancellationToken);

            driverId = data.GetProperty("id").GetInt32();
            userId = data.GetProperty("userId").GetInt32();
            licenseNumber = data.GetProperty("licenseNumber").GetString();
        }

        Assert.False(string.IsNullOrEmpty(licenseNumber));

        var driverToken = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        using (var renamed = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/drivers/{driverId}",
                   dispatcher,
                   new { firstName = "Леся", lastName = "Українка" },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        using var profile = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/users/{userId}",
            driverToken,
            body: null,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

        var data2 = await FleetApi.DataAsync(profile, cancellationToken);

        Assert.Equal("Леся", data2.GetProperty("firstName").GetString());

        Assert.Equal(licenseNumber, data2.GetProperty("licenseNumber").GetString());
    }

    [Fact]
    public async Task A_rename_resending_the_held_vehicle_is_not_refused_for_capacity()
    {
        // A driver can already be over capacity; resending their unchanged vehicle must not block a rename.
        // The state is set directly because the API refuses to create it in one step.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId, cancellationToken);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            await Seed.DeliveryAsync(
                context, cancellationToken, clientId: null, driverId: new DriverId(driverId));
        }

        // The seeded delivery weighs 12.5 kg and is Pending, so this leaves the driver over capacity.
        await factory.Database.ExecuteAsync(
            $"UPDATE vehicles SET capacity_kg = 5 WHERE id = {vehicleId}",
            cancellationToken);

        using var renamed = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { firstName = "Леся", vehicleId },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var data = await FleetApi.DataAsync(renamed, cancellationToken);

        Assert.Equal("Леся", data.GetProperty("firstName").GetString());
        Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
    }

    [Fact]
    public async Task Getting_one_driver_names_the_vehicle_they_hold()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId, cancellationToken);

        using var fetched = await FleetApi.SendAsync(
            client, HttpMethod.Get, $"/api/drivers/{driverId}", token, body: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);

        var data = await FleetApi.DataAsync(fetched, cancellationToken);

        Assert.Equal(driverId, data.GetProperty("id").GetInt32());
        Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
        Assert.Equal("Рено Мастер", data.GetProperty("vehicleModel").GetString());
        Assert.False(
            string.IsNullOrWhiteSpace(data.GetProperty("vehicleLicensePlate").GetString()),
            "The driver was fetched without the plate of the vehicle they hold.");
    }

    [Fact]
    public async Task An_update_naming_only_the_licence_number_leaves_both_names_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId: null, cancellationToken);

        using var updated = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { licenseNumber = "ВІ909090" },
            cancellationToken);

        var data = await FleetApi.DataAsync(updated, cancellationToken);

        Assert.Equal("ВІ909090", data.GetProperty("licenseNumber").GetString());
        Assert.Equal("Тарас", data.GetProperty("firstName").GetString());
        Assert.Equal("Шевченко", data.GetProperty("lastName").GetString());
    }

    [Fact]
    public async Task A_blank_name_is_refused_naming_the_field()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId: null, cancellationToken);

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { firstName = string.Empty },
            cancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        var error = (await FleetApi.ReadAsync(refused, cancellationToken)).GetProperty("error");

        Assert.Equal(nameof(ErrorCode.COMMON_VALIDATION_FAILED), error.GetProperty("code").GetString());

        // "firstName", not "firstName.value": a form can only attach a message to an input it has.
        Assert.True(error.GetProperty("fields").TryGetProperty("firstName", out _));

        await using var context = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        Assert.Equal(
            0,
            await context.Users.CountAsync(row => row.FirstName == string.Empty, cancellationToken));
    }

    [Fact]
    public async Task An_update_that_omits_the_vehicle_leaves_the_assignment_alone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId, cancellationToken);

        using var updated = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { licenseNumber = "ВІ777777" },
            cancellationToken);

        var data = await FleetApi.DataAsync(updated, cancellationToken);

        Assert.Equal("ВІ777777", data.GetProperty("licenseNumber").GetString());
        Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
    }

    [Fact]
    public async Task Reassigning_the_vehicle_a_driver_already_holds_is_a_no_op()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId, cancellationToken);

        using var updated = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { vehicleId },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var data = await FleetApi.DataAsync(updated, cancellationToken);

        Assert.Equal(vehicleId, data.GetProperty("vehicleId").GetInt32());
    }

    [Fact]
    public async Task Assigning_a_vehicle_that_does_not_exist_is_not_found()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var driverId = await NewDriverAsync(client, token, vehicleId: null, cancellationToken);

        using var refused = await FleetApi.SendAsync(
            client,
            HttpMethod.Put,
            $"/api/drivers/{driverId}",
            token,
            new { vehicleId = 999999 },
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
    }

    [Fact]
    public async Task Deleting_a_driver_with_an_active_delivery_succeeds_and_leaves_it_unassigned()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);

        int driverId;
        int userId;

        using (var created = await CreateDriverAsync(
                   client, token, FleetApi.UniqueEmail(), vehicleId, cancellationToken))
        {
            var data = await FleetApi.DataAsync(created, cancellationToken);

            driverId = data.GetProperty("id").GetInt32();
            userId = data.GetProperty("userId").GetInt32();
        }

        int deliveryId;

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var delivery = await Seed.DeliveryAsync(
                context, cancellationToken, clientId: null, driverId: new DriverId(driverId));

            deliveryId = delivery.Id;
        }

        using (var deleted = await FleetApi.SendAsync(
                   client, HttpMethod.Delete, $"/api/drivers/{driverId}", token, body: null, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);

            Assert.True((await FleetApi.ReadAsync(deleted, cancellationToken))
                .GetProperty("success")
                .GetBoolean());
        }

        await using var after = await factory.Database.ContextFactory.CreateDbContextAsync(cancellationToken);

        Assert.Equal(0, await after.Drivers.CountAsync(row => row.Id == new DriverId(driverId), cancellationToken));
        Assert.Equal(0, await after.Users.CountAsync(row => row.Id == userId, cancellationToken));

        Assert.Equal(
            1,
            await after.Deliveries.CountAsync(
                row => row.Id == deliveryId && row.DriverId == null,
                cancellationToken));

        Assert.Equal(1, await after.Vehicles.CountAsync(row => row.Id == vehicleId, cancellationToken));
    }

    [Fact]
    public async Task The_list_names_the_vehicle_each_driver_holds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);
        var vehicleId = await NewVehicleAsync(client, token, cancellationToken);

        await NewDriverAsync(client, token, vehicleId, cancellationToken);
        await NewDriverAsync(client, token, vehicleId: null, cancellationToken);

        using var listed = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/drivers", token, body: null, cancellationToken);

        var rows = (await FleetApi.ItemsAsync(listed, cancellationToken)).EnumerateArray().ToArray();

        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, row => row.GetProperty("vehicleModel").GetString() == "Рено Мастер");
        Assert.Contains(rows, row => row.GetProperty("vehicleId").ValueKind == JsonValueKind.Null);

        foreach (var row in rows)
        {
            Assert.False(row.TryGetProperty("vehicle", out _));
            Assert.False(row.TryGetProperty("shifts", out _));
            Assert.False(row.TryGetProperty("deliveries", out _));
        }
    }

    [Fact]
    public async Task An_id_with_no_row_is_not_found()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var token = await FleetApi.TokenAsync(factory, client, UserRole.Dispatcher, cancellationToken);

        foreach (var (method, body) in new (HttpMethod Method, object? Body)[]
                 {
                     (HttpMethod.Get, null),
                     (HttpMethod.Put, new { licenseNumber = "ВІ111111" }),
                     (HttpMethod.Delete, null),
                 })
        {
            using var response = await FleetApi.SendAsync(
                client, method, "/api/drivers/999999", token, body, cancellationToken);

            await FleetApi.AssertFailureAsync(
                response, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }
    }

    [Fact]
    public async Task A_signed_in_client_is_refused_by_the_guard_and_an_anonymous_caller_by_the_scheme()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var clientToken = await FleetApi.TokenAsync(factory, client, UserRole.Client, cancellationToken);

        using (var forbidden = await FleetApi.SendAsync(
                   client, HttpMethod.Get, "/api/drivers", clientToken, body: null, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                forbidden, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using var anonymous = await FleetApi.SendAsync(
            client, HttpMethod.Get, "/api/drivers", token: null, body: null, cancellationToken);

        await FleetApi.AssertFailureAsync(
            anonymous, HttpStatusCode.Unauthorized, ErrorCode.AUTH_UNAUTHENTICATED, cancellationToken);
    }

    [Fact]
    public async Task An_admin_gets_the_same_success_a_dispatcher_does()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var created = await CreateDriverAsync(
            client, admin, FleetApi.UniqueEmail(), vehicleId: null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
    }

    // Upper-case: the stored form, so tests can compare it with what comes back.
    private static string UniqueLicence() => "AB" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static Task<HttpResponseMessage> CreateDriverAsync(
        HttpClient client,
        string token,
        string email,
        int? vehicleId,
        CancellationToken cancellationToken) =>
        CreateDriverAsync(client, token, email, vehicleId, UniqueLicence(), cancellationToken);

    private static Task<HttpResponseMessage> CreateDriverAsync(
        HttpClient client,
        string token,
        string email,
        int? vehicleId,
        string licenseNumber,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/drivers",
            token,
            new
            {
                firstName = "Тарас",
                lastName = "Шевченко",
                email,
                password = FleetApi.Password,
                licenseNumber,
                vehicleId,
            },
            cancellationToken);

    private static async Task<int> NewDriverAsync(
        HttpClient client,
        string token,
        int? vehicleId,
        CancellationToken cancellationToken)
    {
        using var response = await CreateDriverAsync(
            client, token, FleetApi.UniqueEmail(), vehicleId, cancellationToken);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }

    private static async Task<int> NewVehicleAsync(
        HttpClient client,
        string token,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Post,
            "/api/vehicles",
            token,
            new
            {
                model = "Рено Мастер",
                licensePlate = FleetApi.UniquePlate(),
                capacityKg = 1200m,
                mileage = 42_000,
                nextMaintenanceDate = "2026-12-01",
            },
            cancellationToken);

        return (await FleetApi.DataAsync(response, cancellationToken)).GetProperty("id").GetInt32();
    }
}
