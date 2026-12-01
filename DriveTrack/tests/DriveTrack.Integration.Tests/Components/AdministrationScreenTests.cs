using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Admin;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class AdministrationScreenTests
{
    private static readonly ClientAccount[] Clients =
    [
        new(new UserId(11), new ClientId(1), "Олена", "Петренко", "olena@drivetrack.test", "+380441234567"),
        new(new UserId(12), new ClientId(2), "Марія", "Коваль", "maria@drivetrack.test", "+380509876543"),
    ];

    private static readonly DispatcherAccount[] Dispatchers =
    [
        new(new UserId(21), "Ігор", "Ковальчук", "ihor@drivetrack.test"),
        new(new UserId(22), "Богдан", "Мельник", "bohdan@drivetrack.test"),
    ];

    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HeaderCell = new(
        @"<th\b[^>]*>(?<body>.*?)</th>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ActionsHeader = new(
        @"<th\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</th>",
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

    private static readonly Regex ActionsCell = new(
        @"<td\b[^>]*class=""[^""]*\bdt-table-actions\b[^""]*""[^>]*>(?<body>.*?)</td>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task The_client_screen_puts_every_client_in_the_shared_table()
    {
        var html = await RenderClientsAsync();

        Assert.Contains("dt-table-scroll", html, StringComparison.Ordinal);
        Assert.Equal(Clients.Length, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-status"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-table-empty"));

        // Decoded first: the encoder writes an E.164 leading plus as a character reference.
        var text = WebUtility.HtmlDecode(html);

        foreach (var account in Clients)
        {
            Assert.Contains(account.FirstName, text, StringComparison.Ordinal);
            Assert.Contains(account.LastName, text, StringComparison.Ordinal);
            Assert.Contains(account.Email, text, StringComparison.Ordinal);
            Assert.Contains(account.PhoneNumber, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_client_screen_offers_an_edit_and_a_delete_on_every_row_with_an_icon_each()
    {
        var html = await RenderClientsAsync();

        Assert.Equal(Clients.Length, SharedMarkup.Occurrences(html, "dt-client-edit"));
        Assert.Equal(Clients.Length, SharedMarkup.Occurrences(html, "dt-client-delete"));

        foreach (var action in new[] { "dt-client-edit", "dt-client-delete" })
        {
            var body = SharedMarkup.ElementWithClass(html, "button", action);
            var text = SharedMarkup.TextOf(body);

            Assert.Contains("<svg", body, StringComparison.Ordinal);
            Assert.True(SharedMarkup.IsUkrainian(text), $"The '{action}' action reads '{text}'.");
            Assert.False(SharedMarkup.HasLatinWord(text), $"The '{action}' action reads '{text}'.");
        }
    }

    [Fact]
    public async Task A_dispatcher_reading_the_roster_is_offered_no_action_that_could_only_fail()
    {
        // Hiding is a convenience; IAccessGuard in the service still refuses the write.
        var html = await RenderClientsAsync(UserRole.Dispatcher);

        Assert.Equal(Clients.Length, SharedMarkup.Occurrences(html, "dt-table-row"));
        Assert.Contains(Clients[0].Email, html, StringComparison.Ordinal);

        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-client-edit"));
        Assert.Equal(0, SharedMarkup.Occurrences(html, "dt-client-delete"));
    }

    [Fact]
    public async Task The_client_screen_edits_through_the_shared_dialog_and_never_pre_fills_a_password()
    {
        var html = await RenderClientsAsync();

        Assert.Contains(@"class=""dt-dialog""", html, StringComparison.Ordinal);
        Assert.Contains(@"aria-modal=""true""", html, StringComparison.Ordinal);
        Assert.Contains("dt-client-save", html, StringComparison.Ordinal);

        var password = Regex.Match(
            html,
            @"<input[^>]*id=""client-password""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(password.Success, "The edit dialog has no password field.");
        Assert.Contains(@"type=""password""", password.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("value=", password.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_client_edit_dialog_carries_the_address_an_administrator_may_change()
    {
        var html = await RenderClientsAsync();

        var email = Regex.Match(
            html,
            @"<input[^>]*id=""client-email""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(email.Success, "The edit dialog has no email field.");
        Assert.Contains(@"type=""email""", email.Value, StringComparison.Ordinal);

        // A static render can't reach ShowEditAsync, so whether the box is filled is asserted below.
    }

    [Fact]
    public void The_client_edit_form_opens_carrying_the_row_and_sends_every_field_back()
    {
        // The address has a rule, so an unfilled box would be refused 422 rather than read as unchanged.
        var form = new ClientEditForm();

        form.Fill(Clients[0]);

        Assert.Equal("Олена", form.FirstName, StringComparer.Ordinal);
        Assert.Equal("Петренко", form.LastName, StringComparer.Ordinal);
        Assert.Equal("olena@drivetrack.test", form.Email, StringComparer.Ordinal);
        Assert.Equal("+380441234567", form.PhoneNumber, StringComparer.Ordinal);

        Assert.Null(form.Password);

        var command = form.ToCommand();

        Assert.True(command.Email.HasValue);
        Assert.Equal("olena@drivetrack.test", command.Email.Value, StringComparer.Ordinal);
        Assert.True(command.FirstName.HasValue);
        Assert.Equal("Олена", command.FirstName.Value, StringComparer.Ordinal);
        Assert.True(command.PhoneNumber.HasValue);
        Assert.Equal("+380441234567", command.PhoneNumber.Value, StringComparer.Ordinal);

        // A present null here would clear the password on every edit.
        Assert.False(command.Password.HasValue);

        form.Password = "Новий-Пароль-1";

        var withPassword = form.ToCommand();

        Assert.True(withPassword.Password.HasValue);
        Assert.Equal("Новий-Пароль-1", withPassword.Password.Value, StringComparer.Ordinal);
        Assert.Equal("olena@drivetrack.test", withPassword.Email.Value, StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_client_screen_confirms_a_deletion_before_it_happens()
    {
        var html = await RenderClientsAsync();

        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);
        Assert.Contains("dt-confirm-cancel", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_dispatcher_screen_lists_creates_edits_and_deletes()
    {
        var html = await RenderDispatchersAsync();

        Assert.Equal(Dispatchers.Length, SharedMarkup.Occurrences(html, "dt-table-row"));

        foreach (var account in Dispatchers)
        {
            Assert.Contains(account.FirstName, html, StringComparison.Ordinal);
            Assert.Contains(account.Email, html, StringComparison.Ordinal);
        }

        Assert.Contains("dt-dispatcher-new", html, StringComparison.Ordinal);
        Assert.Contains("dt-dispatcher-create", html, StringComparison.Ordinal);
        Assert.Equal(Dispatchers.Length, SharedMarkup.Occurrences(html, "dt-dispatcher-edit"));
        Assert.Equal(Dispatchers.Length, SharedMarkup.Occurrences(html, "dt-dispatcher-delete"));
        Assert.Contains("dt-confirm-accept", html, StringComparison.Ordinal);

        Assert.Equal(3, SharedMarkup.Occurrences(html, @"class=""dt-dialog"""));
    }

    [Fact]
    public async Task The_dispatcher_creation_dialog_asks_for_the_address_and_the_edit_dialog_does_not()
    {
        var html = await RenderDispatchersAsync();

        Assert.Contains(@"id=""new-dispatcher-email""", html, StringComparison.Ordinal);
        Assert.Contains(@"id=""dispatcher-password""", html, StringComparison.Ordinal);
        Assert.DoesNotContain(@"id=""dispatcher-email""", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_word_a_screen_renders_of_its_own_is_Ukrainian(bool clients)
    {
        // Rows are data (emails are Latin), so only the chrome is checked.
        var html = clients ? await RenderClientsAsync() : await RenderDispatchersAsync();

        var chrome = new List<string> { SharedMarkup.ElementWithClass(html, "thead", "dt-table-head") };

        chrome.AddRange(Matches(html, @"<h1[^>]*>(?<body>.*?)</h1>"));
        chrome.AddRange(Matches(html, @"<h2[^>]*dt-dialog-title[^>]*>(?<body>.*?)</h2>"));
        chrome.AddRange(Matches(html, @"<label[^>]*>(?<body>.*?)</label>"));
        chrome.AddRange(Matches(html, @"<div[^>]*form-text[^>]*>(?<body>.*?)</div>"));

        Assert.NotEmpty(chrome);

        foreach (var fragment in chrome)
        {
            var text = SharedMarkup.TextOf(fragment);

            Assert.True(SharedMarkup.IsUkrainian(text), $"A rendered fragment reads '{text}'.");
            Assert.False(SharedMarkup.HasLatinWord(text), $"A rendered fragment reads '{text}'.");
        }
    }

    [Fact]
    public void Neither_screen_takes_an_authorization_decision_of_its_own()
    {
        // IAccessGuard.RequireRole in the service is the only place a request is refused for its role, so
        // no authorization construct belongs in the markup.
        foreach (var name in new[] { "ClientsPage.razor", "DispatchersPage.razor" })
        {
            var screen = SharedMarkup.ReadComponent("Pages", "Admin", name);

            Assert.Contains("@attribute [Authorize]", screen, StringComparison.Ordinal);

            // Comments are stripped first so prose that mentions roles isn't flagged.
            var markup = WithoutComments(screen);

            Assert.DoesNotContain("<AuthorizeView", markup, StringComparison.Ordinal);
            Assert.DoesNotContain("[Authorize(Roles", markup, StringComparison.Ordinal);
        }

        var offenders = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .Where(path => WithoutComments(File.ReadAllText(path))
                .Contains("<AuthorizeView", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Neither_controller_states_a_role_of_its_own()
    {
        var api = Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Api");

        var offenders = Directory
            .GetFiles(api, "*Controller.cs", SearchOption.AllDirectories)
            .Where(path =>
            {
                var source = File.ReadAllText(path);

                return source.Contains("[Authorize(Roles", StringComparison.Ordinal)
                    || source.Contains("Policy =", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_guard_still_has_exactly_the_decisions_the_system_makes()
    {
        // A pinned list: each member answers a question no other member can express. Changing it needs a
        // deliberate justification.
        var members = typeof(IAccessGuard)
            .GetMethods()
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                "RequireAssignedDriver",
                "RequireChatParticipant",
                "RequireDeliveryComposer",
                "RequireReviewAuthor",
                "RequireReviewOwner",
                "RequireRole",
                "RequireScope",
                "RequireSelf",
                "RequireShiftOwner",
                "RequireShiftScope",
            ],
            members);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_screen_carries_its_heading_in_the_shared_page_head(bool clients)
    {
        // <h1>: FocusOnNavigate Selector="h1" in Routes.razor needs one to move keyboard focus.
        var html = clients ? await RenderClientsAsync() : await RenderDispatchersAsync();

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);

        Assert.Contains("<svg", body, StringComparison.Ordinal);

        if (clients)
        {
            // An administrator can't create client accounts, so nothing sits beside the heading.
            Assert.DoesNotContain("<button", body, StringComparison.Ordinal);

            return;
        }

        // `dt-dispatcher-new`, not `-create`: the create dialog's confirm button already uses that name.
        Assert.Contains("dt-dispatcher-new", body, StringComparison.Ordinal);
        Assert.Contains("btn-primary", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "dt-client-edit", "dt-client-delete")]
    [InlineData(false, "dt-dispatcher-edit", "dt-dispatcher-delete")]
    public async Task Every_row_action_sits_in_the_shared_actions_cell(
        bool clients,
        string edit,
        string delete)
    {
        // DtDataTable right-aligns through `td.dt-table-actions`, so the cell must carry that class.
        var html = clients ? await RenderClientsAsync() : await RenderDispatchersAsync();

        var cells = ActionsCell.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        // Before the count: `0 == 0` would pass with no rows.
        Assert.NotEmpty(cells);

        Assert.Equal(SharedMarkup.Occurrences(html, "dt-table-row"), cells.Length);

        foreach (var cell in cells)
        {
            Assert.Contains(edit, cell, StringComparison.Ordinal);
            Assert.Contains(delete, cell, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("dt-row-actions", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dispatcher_reading_the_roster_gets_an_actions_cell_with_nothing_in_it()
    {
        // The per-cell label must sit inside the same @if as the buttons, or a dispatcher's phone card shows
        // an empty actions row.
        var html = await RenderClientsAsync(UserRole.Dispatcher);

        var cells = ActionsCell.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        // The cell is still rendered: a row one cell short of its heading row is a table whose
        // columns no longer line up.
        Assert.NotEmpty(cells);
        Assert.Equal(SharedMarkup.Occurrences(html, "dt-table-row"), cells.Length);

        foreach (var cell in cells)
        {
            Assert.Equal(string.Empty, SharedMarkup.TextOf(cell));
            Assert.DoesNotContain("dt-client-label", cell, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true, "dt-client-label")]
    [InlineData(false, "dt-dispatcher-label")]
    public async Task Every_cell_carries_its_own_name_for_the_phone_layout(bool clients, string label)
    {
        // Below the phone breakpoint the thead is dropped, so each cell's label must match its column
        // heading. Checked cell by cell, since totals can hide a missing label.
        var html = clients ? await RenderClientsAsync() : await RenderDispatchersAsync();

        var columns = HeaderCell.Matches(html)
            .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
            .ToArray();

        Assert.NotEmpty(columns);

        var rows = BodyRow.Matches(html)
            .Select(match => match.Groups["body"].Value)
            .ToArray();

        Assert.NotEmpty(rows);

        var span = LabelSpan(label);

        foreach (var row in rows)
        {
            var cells = Cell.Matches(row)
                .Select(match => match.Groups["body"].Value)
                .ToArray();

            Assert.Equal(columns.Length, cells.Length);

            for (var index = 0; index < cells.Length; index++)
            {
                var names = span.Matches(cells[index])
                    .Select(match => SharedMarkup.TextOf(match.Groups["body"].Value))
                    .ToArray();

                Assert.Equal(new[] { columns[index] }, names);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_actions_column_keeps_its_name_without_printing_it(bool clients)
    {
        // The actions heading is visually hidden but kept for screen readers.
        var html = clients ? await RenderClientsAsync() : await RenderDispatchersAsync();

        var actions = ActionsHeader.Match(html);

        Assert.True(actions.Success, "The table has no actions heading.");
        Assert.Contains("dt-visually-hidden", actions.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Contains("Дії", actions.Groups["body"].Value, StringComparison.Ordinal);
    }

    private static Regex LabelSpan(string label) => new(
        $@"<span\b[^>]*class=""[^""]*\b{Regex.Escape(label)}\b[^""]*""[^>]*>(?<body>.*?)</span>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static string WithoutComments(string source) =>
        Regex.Replace(source, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

    private static IEnumerable<string> Matches(string html, string pattern) =>
        Regex.Matches(html, pattern, RegexOptions.Singleline, TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["body"].Value);

    internal static Task<string> RenderClientsAsync(UserRole role = UserRole.Admin) =>
        RenderAsync<Web.Components.Pages.Admin.ClientsPage>(
            role,
            services => services.AddSingleton<IClientAdministrationService>(new StubClients()));

    internal static Task<string> RenderDispatchersAsync() =>
        RenderAsync<Web.Components.Pages.Admin.DispatchersPage>(
            UserRole.Admin,
            services => services.AddSingleton<IDispatcherAdministrationService>(new StubDispatchers()));

    private static Task<string> RenderAsync<TComponent>(
        UserRole role,
        Action<IServiceCollection> roster)
        where TComponent : IComponent =>
        ComponentRenderer.RenderAsync<TComponent>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(role));

                roster(services);
            });

    private sealed class StubCaller(UserRole role) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => role;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    // Every write throws, so a screen that wrote during render fails loudly.
    private sealed class StubClients : IClientAdministrationService
    {
        public Task<Paged<ClientAccount>> ListAsync(
            ListClientsQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<ClientAccount>(Clients, query.Offset, query.Limit));

        public Task<IReadOnlyList<ClientAccount>> ListAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClientAccount>>(Clients);

        public Task<ClientAccount> GetAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered screen does not read one client.");

        public Task<ClientAccount> UpdateAsync(
            UserId userId,
            UpdateClientCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");
    }

    private sealed class StubDispatchers : IDispatcherAdministrationService
    {
        public Task<DispatcherAccount> CreateAsync(
            CreateDispatcherCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<Paged<DispatcherAccount>> ListAsync(
            ListDispatchersQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<DispatcherAccount>(Dispatchers, query.Offset, query.Limit));

        public Task<DispatcherAccount> GetAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered screen does not read one dispatcher.");

        public Task<DispatcherAccount> UpdateAsync(
            UserId userId,
            UpdateDispatcherCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");
    }
}
