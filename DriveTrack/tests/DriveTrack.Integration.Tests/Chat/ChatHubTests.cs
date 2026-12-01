using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using DriveTrack.Application.Chat;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DriveTrack.Integration.Tests.Chat;

public class ChatHubTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Delivery = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(2);

    private static readonly DateTimeOffset Instant = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_driver_opening_their_own_thread_is_given_its_history()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);

        await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "Виїхав.", Instant, cancellationToken);

        var connection = await world.ConnectAsync(driver, cancellationToken);

        var thread = await connection.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        Assert.Equal(driver.DriverId!.Value, thread.DriverId.Value);
        Assert.NotEqual(driver.UserId, thread.DriverId.Value);

        var message = Assert.Single(thread.Messages);

        Assert.Equal("Виїхав.", message.Text);
        Assert.Equal(driver.UserId, message.SenderUserId);
    }

    [Fact]
    public async Task A_driver_opening_another_drivers_thread_is_refused_and_told_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var intruder = await world.DriverAsync(cancellationToken);
        var other = await world.DriverAsync(cancellationToken, "Олена", "Мельник");

        await world.SeedMessageAsync(
            other.DriverId!.Value, other.UserId, "Приватна розмова.", Instant, cancellationToken);

        var connection = await world.ConnectAsync(intruder, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync<ChatThread>(
                "JoinThread", other.DriverId!.Value, cancellationToken));

        AssertRefusal(failure, ErrorCode.AUTH_FORBIDDEN);

        Assert.DoesNotContain("Приватна розмова", failure.Message, StringComparison.Ordinal);

        var received = Listen(connection);

        var owner = await world.ConnectAsync(other, cancellationToken);
        await owner.InvokeAsync("JoinThread", other.DriverId!.Value, cancellationToken);
        await owner.InvokeAsync("Send", other.DriverId!.Value, "Наживо.", cancellationToken);

        Assert.False(await Arrived(received, Silence));

        var join = await Assert.ThrowsAsync<HubException>(
            // The guard answers before the 404, so a driver cannot probe which threads exist.
            () => connection.InvokeAsync<ChatThread>("JoinThread", 999_999, cancellationToken));

        AssertRefusal(join, ErrorCode.AUTH_FORBIDDEN);
        Assert.DoesNotContain(nameof(ErrorCode.CHAT_THREAD_NOT_FOUND), join.Message, StringComparison.Ordinal);

        var send = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync("Send", 999_999, "У порожнечу.", cancellationToken));

        AssertRefusal(send, ErrorCode.AUTH_FORBIDDEN);
        Assert.DoesNotContain(nameof(ErrorCode.CHAT_THREAD_NOT_FOUND), send.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dispatcher_reaches_every_thread_including_lines_another_dispatcher_wrote()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var first = await world.DispatcherAsync(admin.Token, cancellationToken);
        var second = await world.DispatcherAsync(admin.Token, cancellationToken, "Богдан", "Кравець");
        var driver = await world.DriverAsync(cancellationToken);

        await world.SeedMessageAsync(
            driver.DriverId!.Value, second.UserId, "Забери вантаж.", Instant, cancellationToken);

        var connection = await world.ConnectAsync(first, cancellationToken);

        var thread = await connection.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        var message = Assert.Single(thread.Messages);

        Assert.Equal("Забери вантаж.", message.Text);
        Assert.Equal(second.UserId, message.SenderUserId);
        Assert.Equal("Богдан Кравець", message.SenderName);

        Assert.Equal("Петро Шевченко", thread.DriverName);
    }

    [Fact]
    public async Task A_dispatcher_lists_every_driver_by_name_and_a_driver_lists_none()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        var yatsenko = await world.DriverAsync(cancellationToken, "Петро", "Яценко");
        var androsova = await world.DriverAsync(cancellationToken, "Олена", "Андросова");

        var desk = await world.ConnectAsync(dispatcher, cancellationToken);

        var roster = await desk.InvokeAsync<IReadOnlyList<ChatThreadSummary>>(
            "ListThreads", cancellationToken);

        Assert.Equal(2, roster.Count);
        Assert.Contains(roster, entry => entry.DriverId.Value == yatsenko.DriverId);
        Assert.Contains(roster, entry => entry.DriverId.Value == androsova.DriverId);

        Assert.Equal(
            ["Олена Андросова", "Петро Яценко"],
            roster.Select(entry => entry.DriverName).ToArray());

        var cab = await world.ConnectAsync(yatsenko, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => cab.InvokeAsync<IReadOnlyList<ChatThreadSummary>>("ListThreads", cancellationToken));

        AssertRefusal(failure, ErrorCode.AUTH_FORBIDDEN);
    }

    // Є (U+0404) and І (U+0406) precede А (U+0410), so an ordinal sort would misorder them.
    [Fact]
    public async Task The_roster_follows_the_ukrainian_alphabet_rather_than_code_points()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        await world.DriverAsync(cancellationToken, "Ірина", "Коваль");
        await world.DriverAsync(cancellationToken, "Євген", "Коваль");
        await world.DriverAsync(cancellationToken, "Андрій", "Коваль");

        var desk = await world.ConnectAsync(dispatcher, cancellationToken);

        var roster = await desk.InvokeAsync<IReadOnlyList<ChatThreadSummary>>(
            "ListThreads", cancellationToken);

        Assert.Equal(
            ["Андрій Коваль", "Євген Коваль", "Ірина Коваль"],
            roster.Select(entry => entry.DriverName).ToArray());
    }

    [Fact]
    public async Task A_roster_row_carries_the_vehicle_the_plate_and_the_duty_the_driver_capability_answered_with()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        var driving = await world.DriverAsync(cancellationToken, "Олена", "Андросова");
        var resting = await world.DriverAsync(cancellationToken, "Петро", "Яценко");

        await world.PutOnDutyWithAVehicleAsync(
            driving.DriverId!.Value, "Renault Master", "АА1234ВС", Instant, cancellationToken);

        var desk = await world.ConnectAsync(dispatcher, cancellationToken);

        var roster = await desk.InvokeAsync<IReadOnlyList<ChatThreadSummary>>(
            "ListThreads", cancellationToken);

        var equipped = Assert.Single(roster, entry => entry.DriverId.Value == driving.DriverId);

        Assert.Equal("Renault Master", equipped.VehicleModel);
        Assert.Equal("АА1234ВС", equipped.VehicleLicensePlate);
        Assert.True(equipped.OnDuty);

        var bare = Assert.Single(roster, entry => entry.DriverId.Value == resting.DriverId);

        Assert.Null(bare.VehicleModel);
        Assert.Null(bare.VehicleLicensePlate);
        Assert.False(bare.OnDuty);
    }

    [Fact]
    public async Task A_client_and_an_admin_reach_neither_a_thread_nor_the_roster()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var customer = await world.ClientAsync(cancellationToken);
        var driver = await world.DriverAsync(cancellationToken);

        await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "Уже їду.", Instant, cancellationToken);

        foreach (var outsider in new[] { admin, customer })
        {
            var connection = await world.ConnectAsync(outsider, cancellationToken);

            var join = await Assert.ThrowsAsync<HubException>(
                () => connection.InvokeAsync<ChatThread>(
                    "JoinThread", driver.DriverId!.Value, cancellationToken));

            AssertRefusal(join, ErrorCode.AUTH_FORBIDDEN);

            Assert.DoesNotContain("Уже їду", join.Message, StringComparison.Ordinal);

            var roster = await Assert.ThrowsAsync<HubException>(
                () => connection.InvokeAsync<IReadOnlyList<ChatThreadSummary>>(
                    "ListThreads", cancellationToken));

            AssertRefusal(roster, ErrorCode.AUTH_FORBIDDEN);

            var received = Listen(connection);

            var owner = await world.ConnectAsync(driver, cancellationToken);
            await owner.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);
            await owner.InvokeAsync("Send", driver.DriverId!.Value, "Наживо.", cancellationToken);

            Assert.False(await Arrived(received, Silence));
        }
    }

    [Fact]
    public async Task An_anonymous_connection_is_refused_at_the_hub_before_any_service_runs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        using var response = await world.Client.PostAsJsonAsync(
            new Uri("/hubs/chat/negotiate?negotiateVersion=1", UriKind.Relative),
            new { },
            cancellationToken);

        // 401, not the cookie handler's sign-in redirect: the bearer challenge runs last.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var connection = world.Build(token: null);

        await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync(cancellationToken));

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task A_caller_holding_only_the_session_cookie_is_accepted_by_the_hub()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);

        await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "З кабіни.", Instant, cancellationToken);

        var browser = await world.ConnectWithCookieAsync(driver, cancellationToken);

        var thread = await browser.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        Assert.Equal(driver.DriverId!.Value, thread.DriverId.Value);
        Assert.Equal("З кабіни.", Assert.Single(thread.Messages).Text);
    }

    [Fact]
    public async Task A_thread_for_a_driver_that_does_not_exist_is_not_found_after_the_guard_passes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        var connection = await world.ConnectAsync(dispatcher, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync<ChatThread>("JoinThread", 999, cancellationToken));

        AssertRefusal(failure, ErrorCode.CHAT_THREAD_NOT_FOUND);
    }

    [Fact]
    public async Task A_refusal_carries_its_code_and_the_host_never_turns_on_detailed_errors()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var options = world.Factory.Services.GetRequiredService<IOptions<HubOptions>>().Value;

        // Null (unset) behaves as false, so only true is refused.
        Assert.NotEqual(true, options.EnableDetailedErrors);

        var customer = await world.ClientAsync(cancellationToken);
        var connection = await world.ConnectAsync(customer, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync<IReadOnlyList<ChatThreadSummary>>("ListThreads", cancellationToken));

        AssertRefusal(failure, ErrorCode.AUTH_FORBIDDEN);
    }

    [Fact]
    public async Task A_message_a_driver_sends_is_stored_against_the_thread_it_is_read_back_from()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var connection = await world.ConnectAsync(driver, cancellationToken);

        await connection.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);
        await connection.InvokeAsync("Send", driver.DriverId!.Value, "привіт", cancellationToken);

        const string predicate = "text = 'привіт'";

        Assert.Equal(1L, await AdministrationApi.CountAsync(world.Factory, "messages", predicate, cancellationToken));

        Assert.Equal(
            (long)driver.DriverId!.Value,
            Convert.ToInt64(
                await world.Factory.Database.ScalarAsync(
                    $"SELECT driver_id FROM messages WHERE {predicate}", cancellationToken),
                CultureInfo.InvariantCulture));

        Assert.Equal(
            (long)driver.UserId,
            Convert.ToInt64(
                await world.Factory.Database.ScalarAsync(
                    $"SELECT sender_user_id FROM messages WHERE {predicate}", cancellationToken),
                CultureInfo.InvariantCulture));

        var later = await world.ConnectAsync(driver, cancellationToken);

        var thread = await later.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        Assert.Contains(thread.Messages, message => message.Text == "привіт");
    }

    [Fact]
    public async Task A_message_reaches_the_other_participant_without_a_reload()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);
        var driver = await world.DriverAsync(cancellationToken);

        var cab = await world.ConnectAsync(driver, cancellationToken);
        var desk = await world.ConnectAsync(dispatcher, cancellationToken);

        await cab.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);
        await desk.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        var atTheDesk = Listen(desk);
        var inTheCab = Listen(cab);

        await cab.InvokeAsync("Send", driver.DriverId!.Value, "Затримка на годину.", cancellationToken);

        var delivered = await Wait(atTheDesk, Delivery);

        Assert.Equal(driver.DriverId!.Value, delivered.DriverId);
        Assert.Equal("Затримка на годину.", delivered.Message.Text);
        Assert.Equal(driver.UserId, delivered.Message.SenderUserId);
        Assert.Equal("Петро Шевченко", delivered.Message.SenderName);

        Assert.True(delivered.Message.Id > 0);

        Assert.Equal("Затримка на годину.", (await Wait(inTheCab, Delivery)).Message.Text);

        var backInTheCab = Listen(cab);

        await desk.InvokeAsync("Send", driver.DriverId!.Value, "Прийняв, чекаємо.", cancellationToken);

        var answered = await Wait(backInTheCab, Delivery);

        Assert.Equal(driver.DriverId!.Value, answered.DriverId);
        Assert.Equal("Прийняв, чекаємо.", answered.Message.Text);

        Assert.Equal(dispatcher.UserId, answered.Message.SenderUserId);
        Assert.Equal("Ігор Ковальчук", answered.Message.SenderName);
        Assert.True(answered.Message.Id > 0);
    }

    [Fact]
    public async Task A_connection_that_left_a_thread_is_told_nothing_more_about_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);
        var driver = await world.DriverAsync(cancellationToken);

        var cab = await world.ConnectAsync(driver, cancellationToken);
        var desk = await world.ConnectAsync(dispatcher, cancellationToken);

        await cab.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);
        await desk.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        await desk.InvokeAsync("LeaveThread", driver.DriverId!.Value, cancellationToken);

        var atTheDesk = Listen(desk);
        var inTheCab = Listen(cab);

        await cab.InvokeAsync("Send", driver.DriverId!.Value, "Вже в дорозі.", cancellationToken);

        Assert.Equal("Вже в дорозі.", (await Wait(inTheCab, Delivery)).Message.Text);

        Assert.False(await Arrived(atTheDesk, Silence));
    }

    [Fact]
    public async Task A_driver_sending_into_another_drivers_thread_is_refused_and_writes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var intruder = await world.DriverAsync(cancellationToken);
        var other = await world.DriverAsync(cancellationToken, "Олена", "Мельник");

        var connection = await world.ConnectAsync(intruder, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync("Send", other.DriverId!.Value, "Чуже.", cancellationToken));

        AssertRefusal(failure, ErrorCode.AUTH_FORBIDDEN);

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task A_client_and_an_admin_send_into_no_thread_at_all()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var customer = await world.ClientAsync(cancellationToken);
        var driver = await world.DriverAsync(cancellationToken);

        foreach (var outsider in new[] { admin, customer })
        {
            var connection = await world.ConnectAsync(outsider, cancellationToken);

            var failure = await Assert.ThrowsAsync<HubException>(
                () => connection.InvokeAsync(
                    "Send", driver.DriverId!.Value, "Стороннє.", cancellationToken));

            AssertRefusal(failure, ErrorCode.AUTH_FORBIDDEN);
        }

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task Sending_into_a_thread_that_does_not_exist_is_not_found_and_writes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        var connection = await world.ConnectAsync(dispatcher, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync("Send", 999, "У порожнечу.", cancellationToken));

        AssertRefusal(failure, ErrorCode.CHAT_THREAD_NOT_FOUND);

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    // Null is a real input: the screen's draft is null until typed in, and the hub parameter is nullable.
    [InlineData(null)]
    public async Task An_empty_message_is_refused_and_nothing_is_written(string? text)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var connection = await world.ConnectAsync(driver, cancellationToken);

        await connection.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync("Send", driver.DriverId!.Value, text, cancellationToken));

        AssertRefusal(failure, ErrorCode.CHAT_MESSAGE_TEXT_REQUIRED);

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task A_message_over_two_thousand_characters_is_refused_and_nothing_is_written()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var connection = await world.ConnectAsync(driver, cancellationToken);

        await connection.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        var failure = await Assert.ThrowsAsync<HubException>(
            () => connection.InvokeAsync(
                "Send", driver.DriverId!.Value, new string('я', 2001), cancellationToken));

        AssertRefusal(failure, ErrorCode.CHAT_MESSAGE_TEXT_TOO_LONG);

        Assert.Equal(
            0L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));

        await connection.InvokeAsync(
            "Send", driver.DriverId!.Value, new string('я', 2000), cancellationToken);

        Assert.Equal(
            1L,
            await AdministrationApi.CountAsync(world.Factory, "messages", "TRUE", cancellationToken));
    }

    [Fact]
    public async Task A_message_is_stored_and_broadcast_trimmed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var connection = await world.ConnectAsync(driver, cancellationToken);

        await connection.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        var heard = Listen(connection);

        await connection.InvokeAsync("Send", driver.DriverId!.Value, "  привіт \n", cancellationToken);

        Assert.Equal("привіт", (await Wait(heard, Delivery)).Message.Text);

        Assert.Equal(
            "привіт",
            await world.Factory.Database.ScalarAsync("SELECT text FROM messages", cancellationToken));
    }

    [Fact]
    public async Task A_full_length_message_with_a_trailing_newline_is_accepted_and_stored_trimmed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var connection = await world.ConnectAsync(driver, cancellationToken);

        await connection.InvokeAsync("JoinThread", driver.DriverId!.Value, cancellationToken);

        await connection.InvokeAsync(
            "Send",
            driver.DriverId!.Value,
            new string('я', SendMessageCommandValidator.TextMaximumLength) + "\n",
            cancellationToken);

        Assert.Equal(
            (long)SendMessageCommandValidator.TextMaximumLength,
            Convert.ToInt64(
                await world.Factory.Database.ScalarAsync(
                    "SELECT char_length(text) FROM messages", cancellationToken),
                CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task History_is_chronological_and_ties_are_broken_by_id()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);

        var second = await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "друге", Instant, cancellationToken);
        var third = await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "третє", Instant, cancellationToken);
        var first = await world.SeedMessageAsync(
            driver.DriverId!.Value, driver.UserId, "перше", Instant.AddMinutes(-5), cancellationToken);

        var connection = await world.ConnectAsync(driver, cancellationToken);

        var thread = await connection.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        Assert.Equal(
            new[] { first, second, third },
            thread.Messages.Select(message => message.Id).ToArray());
    }

    [Fact]
    public async Task A_conversation_holds_only_its_own_drivers_lines()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var mine = await world.DriverAsync(cancellationToken);
        var theirs = await world.DriverAsync(cancellationToken, "Олена", "Мельник");

        await world.SeedMessageAsync(mine.DriverId!.Value, mine.UserId, "моє", Instant, cancellationToken);
        await world.SeedMessageAsync(theirs.DriverId!.Value, theirs.UserId, "чуже", Instant, cancellationToken);

        var connection = await world.ConnectAsync(mine, cancellationToken);

        var thread = await connection.InvokeAsync<ChatThread>(
            "JoinThread", mine.DriverId!.Value, cancellationToken);

        var message = Assert.Single(thread.Messages);

        Assert.Equal("моє", message.Text);
    }

    [Fact]
    public async Task A_line_whose_sender_was_deleted_still_reads_back_unattributed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var world = await ChatWorld.CreateAsync(postgres.ConnectionString, cancellationToken);

        var driver = await world.DriverAsync(cancellationToken);
        var admin = await world.AdminAsync(cancellationToken);
        var dispatcher = await world.DispatcherAsync(admin.Token, cancellationToken);

        await world.SeedMessageAsync(
            driver.DriverId!.Value, dispatcher.UserId, "Заберіть накладну.", Instant, cancellationToken);

        await world.Factory.Database.ExecuteAsync(
            $"DELETE FROM asp_net_users WHERE id = {dispatcher.UserId}", cancellationToken);

        var connection = await world.ConnectAsync(driver, cancellationToken);

        var thread = await connection.InvokeAsync<ChatThread>(
            "JoinThread", driver.DriverId!.Value, cancellationToken);

        var message = Assert.Single(thread.Messages);

        Assert.Equal("Заберіть накладну.", message.Text);
        Assert.Null(message.SenderUserId);
        Assert.Equal(string.Empty, message.SenderName);
    }

    private static void AssertRefusal(HubException failure, ErrorCode expected)
    {
        Assert.Contains(expected.ToString(), failure.Message, StringComparison.Ordinal);

        foreach (var leak in new[] { "   at ", "SELECT ", "Npgsql", "DriveTrack.Application" })
        {
            Assert.DoesNotContain(leak, failure.Message, StringComparison.Ordinal);
        }
    }

    private sealed record Delivered(int DriverId, ChatMessage Message);

    private static TaskCompletionSource<Delivered> Listen(HubConnection connection)
    {
        var arrived = new TaskCompletionSource<Delivered>(TaskCreationOptions.RunContinuationsAsynchronously);

        connection.On<int, ChatMessage>(
            "ReceiveMessage",
            (driverId, message) => arrived.TrySetResult(new Delivered(driverId, message)));

        return arrived;
    }

    private static async Task<Delivered> Wait(TaskCompletionSource<Delivered> arrived, TimeSpan timeout)
    {
        var completed = await Task.WhenAny(arrived.Task, Task.Delay(timeout));

        Assert.Same(arrived.Task, completed);

        return await arrived.Task;
    }

    private static async Task<bool> Arrived(TaskCompletionSource<Delivered> arrived, TimeSpan timeout)
    {
        var completed = await Task.WhenAny(arrived.Task, Task.Delay(timeout));

        return completed == arrived.Task;
    }
}
