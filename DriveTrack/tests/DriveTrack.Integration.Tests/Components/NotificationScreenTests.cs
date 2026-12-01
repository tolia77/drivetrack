using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Notifications;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Admin;
using DriveTrack.Web.Components.Shared.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class NotificationScreenTests
{
    private static readonly DateTimeOffset Noon =
        new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly NotificationAttemptSummary[] Attempts =
    [
        new(
            2,
            41,
            NotificationKind.StatusChange,
            "olena@drivetrack.test",
            Noon,
            NotificationOutcome.Failed,
            "Не вдалося підключитися до поштового сервера."),
        new(
            1,
            40,
            NotificationKind.StatusChange,
            "maria@drivetrack.test",
            Noon,
            NotificationOutcome.Sent,
            null),
    ];

    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex BodyRow = new(
        @"<tr\b[^>]*class=""[^""]*\bdt-table-row\b[^""]*""[^>]*>(?<body>.*?)</tr>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Cell = new(
        @"<td\b[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex LabelSpan = new(
        @"<span\b[^>]*class=""[^""]*\bdt-notification-label\b[^""]*""[^>]*>(?<body>.*?)</span>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Every_attempt_reaches_the_shared_table_with_its_outcome_and_its_error()
    {
        var html = await RenderAsync(Attempts);

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Equal(Attempts.Length, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-status"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-empty"));

        var text = WebUtility.HtmlDecode(html);

        foreach (var attempt in Attempts)
        {
            Assert.Contains(attempt.Recipient, text, StringComparison.Ordinal);
        }

        Assert.Contains(Attempts[0].Error!, text, StringComparison.Ordinal);

        Assert.True(
            text.IndexOf(Attempts[0].Recipient, StringComparison.Ordinal)
                < text.IndexOf(Attempts[1].Recipient, StringComparison.Ordinal),
            "The newest attempt is not the first row on the screen.");

        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-notification-sent"));
        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-notification-failed"));

        Assert.DoesNotContain(nameof(NotificationOutcome.Sent), text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(NotificationOutcome.Failed), text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(NotificationKind.StatusChange), text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_log_says_so_in_this_screens_own_words()
    {
        var html = await RenderAsync([]);

        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-table-empty"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-row"));

        var empty = SharedMarkup.TextOf(SharedMarkup.ElementWithClass(html, "tr", "dt-table-empty"));

        Assert.True(SharedMarkup.IsUkrainian(empty), $"The empty state reads '{empty}'.");
        Assert.False(SharedMarkup.HasLatinWord(empty), $"The empty state reads '{empty}'.");
    }

    [Fact]
    public async Task The_screen_shows_the_shared_loading_row_while_the_log_is_being_read()
    {
        var html = await ComponentRenderer.RenderFirstPassAsync<Web.Components.Pages.Admin.NotificationsPage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller());
                services.AddSingleton<INotificationLogService>(new NeverAnswers());
            });

        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-table-status"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-empty"));
    }

    [Fact]
    public async Task Every_word_the_screen_renders_of_its_own_is_Ukrainian()
    {
        var html = await RenderAsync(Attempts);

        var chrome = new List<string>
        {
            SharedMarkup.ElementWithClass(html, "thead", "dt-table-head"),
            SharedMarkup.ElementWithClass(html, "span", "dt-notification-sent"),
            SharedMarkup.ElementWithClass(html, "span", "dt-notification-failed"),
        };

        chrome.AddRange(Regex.Matches(html, @"<h1[^>]*>(?<body>.*?)</h1>", RegexOptions.Singleline, TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["body"].Value));

        Assert.NotEmpty(chrome);

        foreach (var fragment in chrome)
        {
            var text = SharedMarkup.TextOf(fragment);

            Assert.True(SharedMarkup.IsUkrainian(text), $"A rendered fragment reads '{text}'.");
            Assert.False(SharedMarkup.HasLatinWord(text), $"A rendered fragment reads '{text}'.");
        }
    }

    [Fact]
    public async Task A_long_log_is_paged_and_the_pager_names_the_whole_of_it()
    {
        var html = await RenderAsync(Page(120));

        Assert.Equal(TableQuery.DefaultPageSize, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.Contains("1–10 з 120 спроб надсилання", html, StringComparison.Ordinal);

        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-note"));
    }

    [Fact]
    public async Task The_screen_asks_for_the_first_page_newest_first()
    {
        var log = new StubLog(Attempts);

        await ComponentRenderer.RenderAsync<Web.Components.Pages.Admin.NotificationsPage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller());
                services.AddSingleton<INotificationLogService>(log);
            });

        var asked = Assert.IsType<ListNotificationAttemptsQuery>(log.Asked);

        Assert.Equal(0, asked.Offset);
        Assert.Equal(TableQuery.DefaultPageSize, asked.Limit);
        Assert.True(asked.Limit <= ListNotificationAttemptsQueryValidator.MaximumLimit);
        Assert.Equal(nameof(NotificationSort.AttemptedAt), asked.Sort);
        Assert.True(asked.Descending);
    }

    // <h1>: FocusOnNavigate in Routes.razor targets it.
    [Fact]
    public async Task The_heading_sits_in_the_shared_page_head()
    {
        var html = await RenderAsync(Attempts);

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);

        Assert.Contains("<svg", body, StringComparison.Ordinal);

        Assert.DoesNotContain("<button", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_cell_carries_its_own_name_for_the_phone_layout()
    {
        var html = await RenderAsync(Attempts);

        var columns = HeaderCell.Matches(html)
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .ToArray();

        Assert.NotEmpty(columns);

        var rows = BodyRow.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var cells = Cell.Matches(row)
                .Select(match => match.Groups["body"].Value)
                .ToArray();

            Assert.Equal(columns.Length, cells.Length);

            for (var index = 0; index < cells.Length; index++)
            {
                var names = LabelSpan.Matches(cells[index])
                    .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
                    .ToArray();

                if (SharedMarkup.TextOf(cells[index]).Length == 0)
                {
                    Assert.Empty(names);

                    continue;
                }

                Assert.Equal(new[] { columns[index] }, names);
            }
        }
    }

    [Fact]
    public void The_screen_takes_no_authorization_decision_of_its_own()
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Admin", "NotificationsPage.razor");

        Assert.Contains("@attribute [Authorize]", screen, StringComparison.Ordinal);

        var markup = Regex.Replace(
            screen, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain("<AuthorizeView", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("[Authorize(Roles", markup, StringComparison.Ordinal);
    }

    private static NotificationAttemptSummary[] Page(int rows) =>
        [
            .. Enumerable.Range(1, rows).Select(index => new NotificationAttemptSummary(
                index,
                index,
                NotificationKind.StatusChange,
                $"client{index}@drivetrack.test",
                Noon,
                NotificationOutcome.Sent,
                null)),
        ];

    internal static Task<string> RenderLogAsync() => RenderAsync(Attempts);

    private static Task<string> RenderAsync(IReadOnlyList<NotificationAttemptSummary> attempts) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Admin.NotificationsPage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller());
                services.AddSingleton<INotificationLogService>(new StubLog(attempts));
            });

    private sealed class StubCaller : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => UserRole.Admin;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    private sealed class StubLog(IReadOnlyList<NotificationAttemptSummary> attempts)
        : INotificationLogService
    {
        public ListNotificationAttemptsQuery? Asked { get; private set; }

        public Task<Paged<NotificationAttemptSummary>> ListAsync(
            ListNotificationAttemptsQuery query,
            CancellationToken cancellationToken)
        {
            Asked = query;

            return Task.FromResult(TestPage.Of(attempts, query.Offset, query.Limit));
        }
    }

    private sealed class NeverAnswers : INotificationLogService
    {
        public Task<Paged<NotificationAttemptSummary>> ListAsync(
            ListNotificationAttemptsQuery query,
            CancellationToken cancellationToken) =>
            new TaskCompletionSource<Paged<NotificationAttemptSummary>>().Task;
    }
}
