using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages;
using DriveTrack.Web.Components.Pages.Chat;
using DriveTrack.Web.Hubs;

// Aliased: plain "Chat" resolves to this suite's own Chat namespace.
using ChatScreen = DriveTrack.Web.Components.Pages.Chat.ChatPage;

namespace DriveTrack.Integration.Tests.Components;

public class ChatScreenTests
{
    [Theory]
    [InlineData(UserRole.Dispatcher, true)]
    [InlineData(UserRole.Driver, true)]
    [InlineData(UserRole.Client, false)]
    [InlineData(UserRole.Admin, false)]
    public void Only_the_two_participants_are_shown_a_conversation(UserRole role, bool participant)
    {
        Assert.Equal(participant, ChatViews.IsParticipant(role));
    }

    [Theory]
    [InlineData(UserRole.Dispatcher, true)]
    [InlineData(UserRole.Driver, false)]
    [InlineData(UserRole.Client, false)]
    [InlineData(UserRole.Admin, false)]
    public void Only_a_dispatcher_is_offered_a_roster(UserRole role, bool roster)
    {
        Assert.Equal(roster, ChatViews.ShowsRoster(role));
    }

    [Theory]
    [InlineData(UserRole.Driver, false, true, false, false)]
    [InlineData(UserRole.Driver, true, true, false, false)]
    [InlineData(UserRole.Dispatcher, true, false, true, false)]
    [InlineData(UserRole.Dispatcher, false, false, false, true)]
    public void The_header_names_whoever_the_caller_is_talking_to(
        UserRole role,
        bool hasThread,
        bool desk,
        bool driverName,
        bool prompt)
    {
        Assert.Equal(desk, ChatViews.NamesTheDispatchDesk(role));
        Assert.Equal(driverName, ChatViews.NamesTheSelectedDriver(role, hasThread));
        Assert.Equal(prompt, ChatViews.AsksForAThread(role, hasThread));
    }

    [Fact]
    public void A_driver_waiting_for_their_own_conversation_is_never_asked_to_pick_one()
    {
        Assert.False(ChatViews.AsksForAThread(UserRole.Driver, hasThread: false));
    }

    [Fact]
    public void A_line_is_set_apart_only_when_the_reader_wrote_it()
    {
        Assert.Equal(
            ChatViews.LineClassName + " " + ChatViews.OwnLineClassName,
            ChatViews.LineClass(senderUserId: 3, viewerUserId: 3));

        Assert.Equal(
            ChatViews.LineClassName + " " + ChatViews.OtherLineClassName,
            ChatViews.LineClass(senderUserId: 4, viewerUserId: 3));

        Assert.Equal(
            ChatViews.LineClassName + " " + ChatViews.OtherLineClassName,
            ChatViews.LineClass(senderUserId: null, viewerUserId: 3));
    }

    [Fact]
    public void Only_the_conversation_that_is_open_is_marked_as_the_current_one()
    {
        Assert.Equal(
            ChatViews.OpenThreadMarkValue,
            ChatViews.OpenThreadMark(driverId: 7, openDriverId: 7));

        // Null rather than "false": Blazor drops a null attribute, while aria-current="false" is still announced.
        Assert.Null(ChatViews.OpenThreadMark(driverId: 7, openDriverId: 8));

        Assert.Null(ChatViews.OpenThreadMark(driverId: 7, openDriverId: null));
    }

    [Fact]
    public void A_day_separator_opens_the_conversation_and_every_later_day_of_it()
    {
        var morning = Local(2026, 9, 7, 9);
        var evening = Local(2026, 9, 7, 21);
        var nextDay = Local(2026, 9, 8, 7);

        Assert.True(ChatViews.StartsADay(previous: null, morning));

        Assert.False(ChatViews.StartsADay(morning, evening));

        Assert.True(ChatViews.StartsADay(evening, nextDay));
    }

    [Fact]
    public void A_day_is_named_today_yesterday_or_by_its_date_and_never_two_of_the_three()
    {
        var now = Local(2026, 9, 8, 12);

        var days = new[]
        {
            now,
            Local(2026, 9, 7, 12),
            Local(2026, 9, 6, 12),
            Local(2025, 7, 4, 12),

            Local(2026, 9, 9, 12),
        };

        foreach (var day in days)
        {
            var named = new[]
            {
                ChatViews.NamesTheDayAsToday(day, now),
                ChatViews.NamesTheDayAsYesterday(day, now),
                ChatViews.NamesTheDayByDate(day, now),
            };

            Assert.Single(named, hit => hit);
        }

        Assert.True(ChatViews.NamesTheDayAsToday(now, now));
        Assert.True(ChatViews.NamesTheDayAsYesterday(Local(2026, 9, 7, 12), now));
        Assert.True(ChatViews.NamesTheDayByDate(Local(2026, 9, 6, 12), now));

        Assert.True(
            ChatViews.NamesTheDayAsYesterday(Local(2026, 9, 7, 23), Local(2026, 9, 8, 10)));
    }

    [Fact]
    public void The_roster_search_reads_the_name_the_vehicle_and_the_plate()
    {
        var row = new ChatThreadSummaryView(
            DriverId: 4,
            DriverName: "Олена Андросова",
            VehicleModel: "Renault Master",
            VehicleLicensePlate: "АА1234ВС",
            OnDuty: true);

        Assert.True(ChatScreen.Matches(row, null));
        Assert.True(ChatScreen.Matches(row, "   "));

        Assert.True(ChatScreen.Matches(row, "Андрос"));
        Assert.True(ChatScreen.Matches(row, "Master"));
        Assert.True(ChatScreen.Matches(row, "АА1234"));

        // Ukrainian plates use Cyrillic letters with Latin twins; no culture comparison equates them.
        Assert.True(ChatScreen.Matches(row, "AA1234"));
        Assert.True(ChatScreen.Matches(row, "AA1234BC"));

        Assert.True(ChatScreen.Matches(row, "master"));

        Assert.False(ChatScreen.Matches(row, "Яценко"));

        var bare = new ChatThreadSummaryView(5, "Петро Яценко", null, null, false);

        Assert.True(ChatScreen.Matches(bare, "Яценко"));
        Assert.False(ChatScreen.Matches(bare, "Master"));
    }

    [Fact]
    public void The_screen_is_authorized_by_session_and_never_by_role()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains("@attribute [Authorize]", screen, StringComparison.Ordinal);
        Assert.Contains("if (!Caller.IsAuthenticated)", screen, StringComparison.Ordinal);

        Assert.Equal(1, SharedMarkup.Occurrences(screen, "Caller.Role"));

        // Razor comments stripped first: prose explaining a rule is not a breach of it.
        var markup = Regex.Replace(
            screen, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain("[Authorize(Roles", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("<AuthorizeView", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void The_screen_takes_every_branch_through_the_decisions_that_are_tested()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor")
            + SharedMarkup.ReadComponent("Pages", "Chat", "ChatLine.razor")
            + SharedMarkup.ReadComponent("Pages", "Chat", "ChatRosterRow.razor")
            + SharedMarkup.ReadComponent("Pages", "Chat", "ChatDaySeparator.razor");

        foreach (var decision in new[]
                 {
                     "ChatViews.IsParticipant",
                     "ChatViews.ShowsRoster",
                     "ChatViews.NamesTheDispatchDesk",
                     "ChatViews.NamesTheSelectedDriver",
                     "ChatViews.AsksForAThread",
                     "ChatViews.LineClass",

                     "ChatViews.OpenThreadMark",
                     "ChatViews.StartsADay",
                     "ChatViews.NamesTheDayAsToday",
                     "ChatViews.NamesTheDayAsYesterday",
                     "ChatViews.NamesTheDayByDate",
                 })
        {
            Assert.Contains(decision, screen, StringComparison.Ordinal);
        }

        Assert.Equal(0, SharedMarkup.Occurrences(screen, "UserRole."));
    }

    [Fact]
    public void A_send_in_flight_disables_the_button_that_started_it()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains(@"disabled=""@_sending""", screen, StringComparison.Ordinal);
        Assert.Contains("_sending = true;", screen, StringComparison.Ordinal);
        Assert.Contains("finally", screen, StringComparison.Ordinal);
        Assert.Contains("_sending = false;", screen, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hub_that_has_dropped_says_so_holds_the_send_control_and_keeps_the_draft()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains("private bool _hubDown;", screen, StringComparison.Ordinal);

        Assert.Contains(
            "public Task ConnectionChangedAsync(bool connected, bool recoverable)",
            screen,
            StringComparison.Ordinal);

        Assert.Contains("_hubDown = !connected;", screen, StringComparison.Ordinal);

        Assert.Contains("_hubGaveUp = !connected && !recoverable;", screen, StringComparison.Ordinal);
        Assert.Contains(@"@Localizer[""ChatConnectionLost""]", screen, StringComparison.Ordinal);
        Assert.Contains(@"@Localizer[""Reload""]", screen, StringComparison.Ordinal);

        Assert.Contains("_hubDown = _handle is null;", screen, StringComparison.Ordinal);

        Assert.Contains("@if (_hubDown)", screen, StringComparison.Ordinal);
        Assert.Contains("dt-chat-dock", screen, StringComparison.Ordinal);

        Assert.Contains(
            @"<fieldset class=""dt-chat-hold"" disabled=""@_hubDown"">",
            screen,
            StringComparison.Ordinal);

        Assert.Contains("_sending || _hubDown)", screen, StringComparison.Ordinal);

        var body = BodyOf(screen, "ConnectionChangedAsync");

        Assert.DoesNotContain("_draft", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_dock_is_not_nested_in_a_conversation_that_may_not_be_open()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        var dock = screen.IndexOf("@if (_hubDown)", StringComparison.Ordinal);
        var conversation = screen.IndexOf("@if (_thread is not null)", StringComparison.Ordinal);

        Assert.True(dock >= 0, "ChatPage.razor renders no dock.");
        Assert.True(conversation >= 0, "ChatPage.razor has no conversation branch.");

        Assert.True(
            dock < conversation,
            "The dock is rendered inside the conversation branch, so a hub that dropped before a "
                + "conversation was opened says nothing at all.");
    }

    [Fact]
    public async Task A_roster_row_renders_the_driver_the_vehicle_the_plate_and_the_duty()
    {
        var open = await RenderRowAsync(
            new ChatThreadSummaryView(4, "Олена Андросова", "Renault Master", "АА1234ВС", true),
            openDriverId: 4);

        Assert.Contains("Олена Андросова", open, StringComparison.Ordinal);
        Assert.Contains("Renault Master", open, StringComparison.Ordinal);
        Assert.Contains("АА1234ВС", open, StringComparison.Ordinal);

        Assert.Contains(Ukrainian("ShiftOpen"), open, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ShiftClosed"), open, StringComparison.Ordinal);

        Assert.Contains(@"aria-current=""true""", open, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_roster_row_that_is_not_the_open_one_carries_no_mark_and_absent_stays_absent()
    {
        var other = await RenderRowAsync(
            new ChatThreadSummaryView(4, "Олена Андросова", "Renault Master", "АА1234ВС", true),
            openDriverId: 5);

        Assert.DoesNotContain("aria-current", other, StringComparison.Ordinal);

        var bare = await RenderRowAsync(
            new ChatThreadSummaryView(5, "Петро Яценко", null, null, false),
            openDriverId: null);

        Assert.Contains("Петро Яценко", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-chat-thread__vehicle", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-chat-thread__plate", bare, StringComparison.Ordinal);

        Assert.Contains(Ukrainian("ShiftClosed"), bare, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ShiftOpen"), bare, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_day_separator_names_today_yesterday_and_an_older_day_by_its_date()
    {
        var now = Local(2026, 9, 8, 12);

        var today = await RenderSeparatorAsync(Local(2026, 9, 8, 9), now);
        var yesterday = await RenderSeparatorAsync(Local(2026, 9, 7, 9), now);
        var older = await RenderSeparatorAsync(Local(2026, 3, 2, 9), now);

        Assert.Contains(Ukrainian("ChatToday"), today, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatYesterday"), today, StringComparison.Ordinal);

        Assert.Contains(Ukrainian("ChatYesterday"), yesterday, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatToday"), yesterday, StringComparison.Ordinal);

        Assert.Contains(
            Local(2026, 3, 2, 9).ToLocalTime().ToString("d", CultureInfo.GetCultureInfo("uk-UA")),
            older,
            StringComparison.Ordinal);

        Assert.DoesNotContain(Ukrainian("ChatToday"), older, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatYesterday"), older, StringComparison.Ordinal);

        Assert.Contains(@"role=""presentation""", today, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_participant_whose_hub_is_up_is_shown_no_dock()
    {
        var html = await ShellCaller.RenderAsync<ChatScreen>(UserRole.Driver);

        // Guards the DoesNotContain below, which would also pass for an empty render.
        Assert.Contains("dt-chat-screen", html, StringComparison.Ordinal);
        Assert.Contains("dt-chat-thread-panel", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-chat-dock", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_is_echoed_optimistically()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains("[JSInvokable]", screen, StringComparison.Ordinal);
        Assert.Equal(1, SharedMarkup.Occurrences(screen, "_thread with"));
    }

    [Theory]
    [InlineData(UserRole.Client)]
    [InlineData(UserRole.Admin)]
    public async Task A_caller_who_is_not_a_participant_is_shown_the_refusal_and_no_conversation(
        UserRole role)
    {
        var html = await ShellCaller.RenderAsync<ChatScreen>(role);

        Assert.Contains(Ukrainian("ChatNotParticipant"), html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-chat-thread-panel", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-chat-roster", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-chat-composer", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    public async Task A_participant_is_shown_the_conversation_and_never_the_refusal(UserRole role)
    {
        var html = await ShellCaller.RenderAsync<ChatScreen>(role);

        Assert.Contains("dt-chat-thread-panel", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatNotParticipant"), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_dispatcher_is_rendered_a_roster_and_asked_to_pick_a_driver()
    {
        var desk = await ShellCaller.RenderAsync<ChatScreen>(UserRole.Dispatcher);
        var cab = await ShellCaller.RenderAsync<ChatScreen>(UserRole.Driver);

        Assert.Contains("dt-chat-roster", desk, StringComparison.Ordinal);
        Assert.Contains(Ukrainian("ChatSelectThread"), desk, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-chat-roster", cab, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatSelectThread"), cab, StringComparison.Ordinal);

        Assert.Contains(Ukrainian("ChatDispatchDesk"), cab, StringComparison.Ordinal);
        Assert.DoesNotContain(Ukrainian("ChatDispatchDesk"), desk, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_renders_its_sender_its_text_and_the_time_it_was_sent()
    {
        var sentAt = new DateTimeOffset(2026, 9, 7, 14, 35, 0, TimeSpan.Zero);

        var html = await RenderLineAsync(
            new ChatMessageView(1, 5, "Ігор Ковальчук", sentAt, "Забери вантаж."),
            viewerUserId: 3);

        Assert.Contains("Ігор Ковальчук", html, StringComparison.Ordinal);
        Assert.Contains("Забери вантаж.", html, StringComparison.Ordinal);

        Assert.Contains(
            sentAt.ToLocalTime().ToString("g", CultureInfo.GetCultureInfo("uk-UA")),
            html,
            StringComparison.Ordinal);

        Assert.Contains(
            sentAt.ToLocalTime().ToString("d", CultureInfo.GetCultureInfo("uk-UA")),
            html,
            StringComparison.Ordinal);

        Assert.DoesNotContain(ChatViews.OwnLineClassName, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_readers_own_line_is_set_apart_and_names_them_as_themselves()
    {
        var html = await RenderLineAsync(
            new ChatMessageView(2, 3, "Петро Шевченко", DateTimeOffset.UnixEpoch, "Виїхав."),
            viewerUserId: 3);

        Assert.Contains(ChatViews.OwnLineClassName, html, StringComparison.Ordinal);

        Assert.Contains(Ukrainian("ChatYou"), html, StringComparison.Ordinal);
        Assert.DoesNotContain("Петро Шевченко", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_whose_sender_was_deleted_renders_the_unattributed_label()
    {
        var html = await RenderLineAsync(
            new ChatMessageView(3, null, string.Empty, DateTimeOffset.UnixEpoch, "Заберіть накладну."),
            viewerUserId: 3);

        Assert.Contains(Ukrainian("ChatUnknownSender"), html, StringComparison.Ordinal);
        Assert.Contains("Заберіть накладну.", html, StringComparison.Ordinal);

        Assert.DoesNotContain(ChatViews.OwnLineClassName, html, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_hub_method_adopts_its_caller_before_it_does_anything_else()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Hubs", "ChatHub.cs"));

        var methods = typeof(ChatHub)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.DeclaringType == typeof(ChatHub) && !method.IsSpecialName)
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Vacuity guard: an empty match would let the loop below pass.
        Assert.Equal(["JoinThread", "LeaveThread", "ListThreads", "Send"], methods);

        var offenders = methods
            .Where(name => !BodyOf(source, name).Contains("Adopt();", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(offenders);
    }

    // Local time, so day-boundary assertions do not depend on the build agent's timezone.
    private static DateTimeOffset Local(int year, int month, int day, int hour) =>
        new(new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Local));

    private static Task<string> RenderRowAsync(ChatThreadSummaryView summary, int? openDriverId) =>
        ComponentRenderer.RenderAsync<ChatRosterRow>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [nameof(ChatRosterRow.Summary)] = summary,
                [nameof(ChatRosterRow.OpenDriverId)] = openDriverId,
                [nameof(ChatRosterRow.OnOpen)] = (Func<Task>)(() => Task.CompletedTask),
            });

    private static Task<string> RenderSeparatorAsync(DateTimeOffset sentAt, DateTimeOffset now) =>
        ComponentRenderer.RenderAsync<ChatDaySeparator>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [nameof(ChatDaySeparator.SentAt)] = sentAt,
                [nameof(ChatDaySeparator.Now)] = now,
            });

    private static Task<string> RenderLineAsync(ChatMessageView message, int viewerUserId) =>
        ComponentRenderer.RenderAsync<ChatLine>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [nameof(ChatLine.Message)] = message,
                [nameof(ChatLine.ViewerUserId)] = viewerUserId,
            });

    private static string Ukrainian(string key)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Resources", "UiText.resx");

        var value = XDocument.Load(path)
            .Root!
            .Elements("data")
            .FirstOrDefault(entry => entry.Attribute("name")?.Value == key)
            ?.Element("value")
            ?.Value;

        Assert.True(value is not null, $"UiText.resx has no entry for {key}.");

        return value!;
    }

    private static string BodyOf(string source, string methodName)
    {
        var signature = source.IndexOf(" " + methodName + "(", StringComparison.Ordinal);

        Assert.True(signature >= 0, $"ChatHub.cs declares no method named {methodName}.");

        var open = source.IndexOf('{', signature);

        Assert.True(open >= 0, $"ChatHub.{methodName} has no body.");

        var depth = 0;

        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[open..index];
            }
        }

        Assert.Fail($"ChatHub.{methodName}'s body is not closed.");

        return string.Empty;
    }
}
