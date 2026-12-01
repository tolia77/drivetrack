using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Deliveries;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class DeliveryTimelineTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    // Written out rather than resolved through a localizer, which would pass for every wiring.
    private static readonly Dictionary<DeliveryStatus, string> Labels = new()
    {
        [DeliveryStatus.Pending] = "Очікує",
        [DeliveryStatus.InTransit] = "У дорозі",
        [DeliveryStatus.Delivered] = "Доставлено",
        [DeliveryStatus.Failed] = "Не вручено",
    };

    [Fact]
    public async Task An_empty_timeline_says_it_is_empty_rather_than_rendering_nothing()
    {
        var html = await RenderAsync([]);

        Assert.Contains("Історія цієї доставки поки порожня.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_entry_names_both_statuses_with_the_localized_labels()
    {
        var html = await RenderAsync([Change("Тарас Шевченко", UserRole.Dispatcher)]);

        Assert.Contains("Очікує", html, StringComparison.Ordinal);
        Assert.Contains("У дорозі", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_note_only_entry_renders_its_note_and_no_status()
    {
        var html = SharedMarkup.ElementWithClass(
            await RenderAsync([Note("Залишено на рецепції")]),
            "ol",
            "dt-timeline-list");

        Assert.Contains("Залишено на рецепції", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Очікує", html, StringComparison.Ordinal);
        Assert.DoesNotContain("У дорозі", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_withheld_actor_shows_a_role_and_no_personal_name()
    {
        var html = await RenderAsync([Change(actorName: null, UserRole.Dispatcher)]);

        Assert.DoesNotContain("Шевченко", html, StringComparison.Ordinal);
        Assert.Contains("Диспетчер", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_disclosed_actor_shows_the_name_and_the_role_badge_beside_it()
    {
        var html = await RenderAsync([Change("Тарас Шевченко", UserRole.Dispatcher)]);

        Assert.Contains("Тарас Шевченко", html, StringComparison.Ordinal);

        var actor = SharedMarkup.ElementWithClass(html, "div", "dt-timeline-meta");

        Assert.Contains("dt-badge--role", actor, StringComparison.Ordinal);
        Assert.Contains("Диспетчер", SharedMarkup.TextOf(actor), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_role_a_snapshot_can_hold_has_a_label()
    {
        // Walked rather than listed as theory data, so a new role is covered without adding a row.
        var roles = Enum.GetValues<UserRole>();

        Assert.NotEmpty(roles);

        foreach (var role in roles)
        {
            var html = await RenderAsync([Change(actorName: null, role)]);

            var actor = SharedMarkup.TextOf(
                SharedMarkup.ElementWithClass(html, "div", "dt-timeline-meta"));

            Assert.True(
                SharedMarkup.IsUkrainian(actor),
                $"The entry for role {role} names no actor: it rendered '{actor}'.");
        }
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Failed)]
    public async Task The_select_offers_keep_and_exactly_the_moves_the_lifecycle_allows(DeliveryStatus status)
    {
        var expected = Delivery.NextStatuses(status);
        var html = await RenderAsync([], status, allowStatusChange: true);

        var options = Options(SharedMarkup.ElementWithClass(html, "select", "dt-timeline-next-status"));

        Assert.Equal(string.Empty, options[0].Value);
        Assert.Equal(Labels[status] + " (поточний)", options[0].Text);

        var moves = options.Skip(1).ToArray();

        Assert.Equal(expected.Count, moves.Length);

        foreach (var offered in Enum.GetValues<DeliveryStatus>())
        {
            Assert.Equal(
                expected.Contains(offered),
                moves.Any(option => option.Value == offered.ToString() && option.Text == Labels[offered]));
        }

    }

    [Fact]
    public async Task A_terminal_delivery_offers_no_select_but_still_the_comment_box()
    {
        var html = await RenderAsync([], DeliveryStatus.Delivered, allowStatusChange: true);

        Assert.DoesNotContain("dt-timeline-next-status", html, StringComparison.Ordinal);
        Assert.Contains("<textarea", html, StringComparison.Ordinal);
        Assert.Contains("dt-timeline-submit", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_select_follows_the_history_rather_than_the_status_the_panel_opened_with()
    {
        var html = await RenderAsync(
            [Change(actorName: null, UserRole.Dispatcher)],
            DeliveryStatus.Pending,
            allowStatusChange: true);

        var moves = Options(SharedMarkup.ElementWithClass(html, "select", "dt-timeline-next-status"))
            .Skip(1)
            .Select(option => option.Value)
            .ToArray();

        Assert.Equal(
            Delivery.NextStatuses(DeliveryStatus.InTransit).Select(status => status.ToString()).ToArray(),
            moves);
    }

    [Fact]
    public async Task The_dialog_has_the_artboards_structure()
    {
        var html = await RenderAsync(
            [Change("Тарас Шевченко", UserRole.Dispatcher)],
            DeliveryStatus.Pending,
            allowStatusChange: true);

        var head = SharedMarkup.ElementWithClass(html, "div", "dt-dialog-head");

        Assert.Contains("Історія доставки", head, StringComparison.Ordinal);
        Assert.Contains("dt-dialog-dismiss", head, StringComparison.Ordinal);

        Assert.Contains(">Історія</h3>", html, StringComparison.Ordinal);
        Assert.Contains(">Додати до історії</h3>", html, StringComparison.Ordinal);

        Assert.True(
            html.IndexOf("dt-timeline-next-status", StringComparison.Ordinal)
                < html.IndexOf("<textarea", StringComparison.Ordinal),
            "The status select is not drawn above the comment box.");

        var footer = SharedMarkup.ElementWithClass(html, "div", "dt-dialog-actions");

        Assert.Equal(1, SharedMarkup.Occurrences(footer, "dt-timeline-submit"));
        Assert.Equal(1, SharedMarkup.Occurrences(footer, "dt-timeline-cancel"));
        Assert.Contains("Скасувати", footer, StringComparison.Ordinal);

        Assert.Equal(3, SharedMarkup.Occurrences(html, "<button"));
    }

    [Fact]
    public async Task Only_the_newest_move_tints_its_dot()
    {
        var html = await RenderAsync(
        [
            new(1, null, UserRole.Dispatcher, null, DeliveryStatus.Pending, null, Noon),
            Change(actorName: null, UserRole.Driver),
            Note("Залишено на рецепції"),
        ]);

        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-timeline-dot-"));
        Assert.Contains("dt-timeline-dot-transit", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Keep_sends_a_note_carrying_the_comment()
    {
        var command = Web.Components.Pages.Deliveries.DeliveryTimeline.CommandFor(null, "Залишено на рецепції");

        var note = Assert.IsType<AddDeliveryNoteCommand>(command);

        Assert.Equal("Залишено на рецепції", note.Note);
    }

    [Fact]
    public void A_chosen_status_sends_one_change_carrying_the_status_and_the_comment()
    {
        var command = Web.Components.Pages.Deliveries.DeliveryTimeline.CommandFor(
            DeliveryStatus.Failed,
            "Нікого немає вдома");

        var change = Assert.IsType<ChangeDeliveryStatusCommand>(command);

        Assert.Equal(DeliveryStatus.Failed, change.Status);
        Assert.Equal("Нікого немає вдома", change.Note);
    }

    [Fact]
    public void A_choice_the_reload_no_longer_offers_falls_back_to_keep()
    {
        Assert.Null(Web.Components.Pages.Deliveries.DeliveryTimeline.KeptChoice(
            DeliveryStatus.Delivered,
            Delivery.NextStatuses(DeliveryStatus.Failed)));

        Assert.Null(Web.Components.Pages.Deliveries.DeliveryTimeline.KeptChoice(
            DeliveryStatus.InTransit,
            []));
    }

    [Fact]
    public void A_choice_still_offered_is_kept()
    {
        Assert.Equal(
            DeliveryStatus.Failed,
            Web.Components.Pages.Deliveries.DeliveryTimeline.KeptChoice(
                DeliveryStatus.Failed,
                Delivery.NextStatuses(DeliveryStatus.InTransit)));

        Assert.Null(Web.Components.Pages.Deliveries.DeliveryTimeline.KeptChoice(
            null,
            Delivery.NextStatuses(DeliveryStatus.InTransit)));
    }

    [Fact]
    public async Task The_creation_entry_wears_the_create_glyph_and_a_move_still_wears_edit()
    {
        var create = await IconAsync(Web.Components.Shared.DesignSystem.IconName.Create);
        var edit = await IconAsync(Web.Components.Shared.DesignSystem.IconName.Edit);

        Assert.NotEqual(create, edit);

        var created = await DotAsync(null, DeliveryStatus.Pending);
        var moved = await DotAsync(DeliveryStatus.Pending, DeliveryStatus.InTransit);

        Assert.Contains(create, created, StringComparison.Ordinal);
        Assert.Contains(edit, moved, StringComparison.Ordinal);
        Assert.DoesNotContain(create, moved, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, true)]
    [InlineData(DeliveryStatus.Delivered, false)]
    public async Task The_comment_hint_appears_only_beside_a_status_select(DeliveryStatus status, bool offered)
    {
        var html = await RenderAsync([], status, allowStatusChange: true);

        Assert.Equal(offered, html.Contains("dt-timeline-note-hint", StringComparison.Ordinal));
        Assert.Equal(offered, html.Contains("aria-describedby", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_client_is_not_told_about_a_status_change()
    {
        var html = await RenderAsync([], DeliveryStatus.InTransit, allowStatusChange: false);

        Assert.DoesNotContain("dt-timeline-note-hint", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_comment_hint_is_named_by_the_textarea()
    {
        var html = await RenderAsync([], DeliveryStatus.InTransit, allowStatusChange: true);

        foreach (var (control, hint) in new[]
                 {
                     ("textarea", "dt-timeline-note-hint"),
                 })
        {
            var id = Regex.Match(
                    html,
                    @"<div\b[^>]*\bid=""(?<id>[^""]+)""[^>]*\b" + hint + @"\b",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(5))
                .Groups["id"].Value;

            Assert.False(string.IsNullOrEmpty(id), $"The {hint} carries no id.");
            Assert.Matches(
                new Regex(
                    "<" + control + @"\b[^>]*aria-describedby=""" + Regex.Escape(id) + @"""",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(5)),
                html);
        }
    }

    [Fact]
    public void The_current_entry_is_the_newest_that_moved_the_delivery()
    {
        IReadOnlyList<TimelineEntryView> history =
        [
            Change(actorName: null, UserRole.Dispatcher),
            Note("Залишено на рецепції"),
        ];

        Assert.Equal(0, Web.Components.Pages.Deliveries.DeliveryTimeline.CurrentEntry(history));
        Assert.Equal(-1, Web.Components.Pages.Deliveries.DeliveryTimeline.CurrentEntry([Note("Спробуємо завтра")]));
    }

    [Fact]
    public void A_history_that_moved_nothing_leaves_the_status_where_it_was()
    {
        // Notes carry no status, so the walk skips them rather than reading the newest entry.
        var notes = new[] { Note("Немає нікого вдома"), Note("Спробуємо завтра") };

        Assert.Equal(
            DeliveryStatus.Failed,
            Web.Components.Pages.Deliveries.DeliveryTimeline.LatestStatus(notes, DeliveryStatus.Failed));

        Assert.Equal(
            DeliveryStatus.Pending,
            Web.Components.Pages.Deliveries.DeliveryTimeline.LatestStatus([], DeliveryStatus.Pending));
    }

    [Fact]
    public void The_newest_entry_that_moved_the_delivery_is_the_one_that_counts()
    {
        IReadOnlyList<TimelineEntryView> history =
        [
            Change(actorName: null, UserRole.Dispatcher),
            new(3, null, UserRole.Driver, DeliveryStatus.InTransit, DeliveryStatus.Failed, null, Noon),
            Note("Залишено на рецепції"),
        ];

        Assert.Equal(
            DeliveryStatus.Failed,
            Web.Components.Pages.Deliveries.DeliveryTimeline.LatestStatus(history, DeliveryStatus.Pending));
    }

    [Fact]
    public async Task Every_status_the_enum_declares_renders_a_label()
    {
        var statuses = Enum.GetValues<DeliveryStatus>();

        Assert.NotEmpty(statuses);

        foreach (var status in statuses)
        {
            var html = await ComponentRenderer.RenderAsync<Web.Components.Shared.Display.DeliveryStatusLabel>(
                new Dictionary<string, object?> { ["Status"] = status });

            var label = SharedMarkup.TextOf(html);

            Assert.True(
                SharedMarkup.IsUkrainian(label),
                $"The status {status} renders no label: it rendered '{label}'.");

            Assert.Equal(Labels[status], label);
        }
    }

    [Fact]
    public void The_label_table_covers_every_status()
    {
        // Vacuity guard: a table behind the enum would make the assertions above throw rather than fail.
        Assert.Equal(Enum.GetValues<DeliveryStatus>().Length, Labels.Count);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Failed)]
    public async Task A_viewer_with_no_lifecycle_action_is_offered_no_select(DeliveryStatus status)
    {
        var html = await RenderAsync([], status, allowStatusChange: false);

        Assert.DoesNotContain("dt-timeline-next-status", html, StringComparison.Ordinal);

        Assert.Contains("<textarea", html, StringComparison.Ordinal);
        Assert.Contains("dt-timeline-submit", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_the_panel_renders_is_written_in_Latin()
    {
        // A key that failed to resolve renders its own name, which is Latin here and nowhere else.
        var html = await RenderAsync(
            [Change(actorName: null, UserRole.Driver), Note("Залишено на рецепції")],
            DeliveryStatus.InTransit,
            allowStatusChange: true);

        var texts = SharedMarkup.TextOf(html)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(text => text.Length > 0)
            .ToArray();

        Assert.NotEmpty(texts);
        Assert.DoesNotContain(texts, SharedMarkup.HasLatinWord);
    }

    private static Task<string> RenderAsync(
        IReadOnlyList<TimelineEntryView> entries,
        DeliveryStatus status = DeliveryStatus.Pending,
        bool allowStatusChange = false)
    {
        var parameters = new Dictionary<string, object?>
        {
            ["DeliveryId"] = 1,
            ["Status"] = status,
            ["AllowStatusChange"] = allowStatusChange,
        };

        return ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.DeliveryTimeline>(
            parameters,
            services => services.AddSingleton<IDeliveryService>(new StubTimeline(entries)));
    }

    // An empty value renders as a bare value attribute, which reads back as the empty string.
    private static (string Value, string Text)[] Options(string select) =>
        Regex.Matches(
                select,
                @"<option\b(?<attributes>[^>]*)>(?<text>[^<]*)</option>",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(match => (
                Regex.Match(
                        match.Groups["attributes"].Value,
                        @"\bvalue=""(?<value>[^""]*)""",
                        RegexOptions.None,
                        TimeSpan.FromSeconds(5))
                    .Groups["value"].Value,
                Regex.Replace(match.Groups["text"].Value, @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5)).Trim()))
            .ToArray();

    private static Task<string> IconAsync(Web.Components.Shared.DesignSystem.IconName name) =>
        ComponentRenderer.RenderAsync<Web.Components.Shared.DesignSystem.Icon>(
            new Dictionary<string, object?> { ["Name"] = name });

    private static async Task<string> DotAsync(DeliveryStatus? previous, DeliveryStatus? next) =>
        SharedMarkup.ElementWithClass(
            await ComponentRenderer.RenderAsync<Web.Components.Shared.DesignSystem.DtTimelineEntry>(
                new Dictionary<string, object?>
                {
                    ["PreviousStatus"] = previous,
                    ["NewStatus"] = next,
                    ["When"] = "07.09.2026 12:00",
                }),
            "span",
            "dt-timeline-dot");

    private static TimelineEntryView Change(string? actorName, UserRole role) =>
        new(1, actorName, role, DeliveryStatus.Pending, DeliveryStatus.InTransit, null, Noon);

    private static TimelineEntryView Note(string note) =>
        new(2, null, UserRole.Client, null, null, note, Noon);

    private sealed class StubTimeline(IReadOnlyList<TimelineEntryView> entries) : IDeliveryService
    {
        public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(
            int id,
            CancellationToken cancellationToken) =>
            Task.FromResult(entries);

        public Task<TimelineEntryView> ChangeStatusAsync(
            int id,
            ChangeDeliveryStatusCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Static rendering dispatches no events.");

        public Task<TimelineEntryView> AddNoteAsync(
            int id,
            AddDeliveryNoteCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("Static rendering dispatches no events.");

        public Task<Paged<DeliverySummary>> ListAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
            ListDeliveriesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
            IReadOnlyCollection<int> ids,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<DeliverySummary> CreateAsync(
            CreateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<AssignedDeliverySummary> RequestAsync(
            RequestDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<DeliverySummary> UpdateAsync(
            int id,
            UpdateDeliveryCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");

        public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
            SearchPlacesQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The panel reads only the timeline.");
    }
}
