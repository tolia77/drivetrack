using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Web.Components.Shared.DesignSystem;
using Microsoft.AspNetCore.Components;

namespace DriveTrack.Web.Components.Shared.Screens;

// A screen around one paged table whose view lives in the query string.
public abstract class PagedScreen<TView, TRow, TColumn> : CircuitScopedComponent
    where TView : class
    where TColumn : struct, Enum
{
    private readonly TableView<TView> _view = new();

    // Whether the last move replaced the history entry, which is what a run of keystrokes does.
    private bool _typing;

    // Which load is latest; an overtaken load finishes into nothing.
    private int _version;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromQuery(Name = TableQuery.PageName)]
    public string? PageParameter { get; set; }

    [SupplyParameterFromQuery(Name = TableQuery.SizeName)]
    public string? SizeParameter { get; set; }

    [SupplyParameterFromQuery(Name = TableQuery.SortName)]
    public string? SortParameter { get; set; }

    [SupplyParameterFromQuery(Name = TableQuery.DescendingName)]
    public string? DescendingParameter { get; set; }

    [SupplyParameterFromQuery(Name = TableQuery.SearchName)]
    public string? SearchParameter { get; set; }

    // The page last received; drawn while the next one loads.
    protected Paged<TRow>? Listed { get; private set; }

    protected bool Loading { get; private set; } = true;

    protected TView View => _view.Current ?? ViewFromAddress();

    protected abstract TColumn DefaultSort { get; }

    protected virtual bool DefaultDescending => false;

    protected abstract IReadOnlyCollection<TColumn> Sortable { get; }

    protected virtual bool ReadyToList => true;

    protected abstract TView Compose(int offset, int limit, TColumn sort, bool descending);

    protected abstract (int Offset, int Limit, TColumn Sort, bool Descending) Paging(TView view);

    protected abstract TView Repaged(TView view, int offset, int limit, TColumn sort, bool descending);

    // Null for a value at its default.
    protected virtual void AddFilters(TView view, IDictionary<string, object?> address)
    {
    }

    protected virtual void Adopt(TView view)
    {
    }

    protected virtual void OnListed(Paged<TRow> page)
    {
    }

    // Null when the read was refused and the refusal is already on screen.
    protected abstract Task<Paged<TRow>?> FetchAsync(TView view);

    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();

        if (!ReadyToList)
        {
            Loading = false;

            return;
        }

        // Back/Forward/links are adopted and loaded; this table's own write coming back is ignored.
        var view = ViewFromAddress();

        if (!_view.Arrived(view))
        {
            return;
        }

        Adopt(view);

        // A navigated-to view is its own history entry, so the next keystroke must push.
        _typing = false;

        await LoadAsync();
    }

    protected async Task LoadAsync()
    {
        var view = View;
        var version = ++_version;

        Loading = true;

        // Rendered before the await, or the loading row never reaches the browser on a refetch.
        StateHasChanged();

        try
        {
            var page = await FetchAsync(view);

            if (version != _version || page is null)
            {
                return;
            }

            // A write emptied this page (e.g. last row deleted): fall back to the last page that exists.
            if (TableQuery.FallbackPage(page) is { } last)
            {
                var (_, limit, sort, descending) = Paging(view);

                // A correction rather than a step: it replaces the entry for the page that is gone.
                _typing = true;

                await MoveAsync(Repaged(view, TableQuery.Offset(last, limit), limit, sort, descending), replace: true);

                // The correction was not a keystroke: the next one starts a run of its own.
                _typing = false;

                return;
            }

            Listed = page;

            OnListed(page);
        }
        finally
        {
            if (version == _version)
            {
                Loading = false;
            }
        }
    }

    protected async Task MoveAsync(TView next, bool replace)
    {
        ArgumentNullException.ThrowIfNull(next);

        if (Equals(next, _view.Current))
        {
            return;
        }

        _view.Moved(next);

        // The first keystroke of a run pushes a history entry and the rest replace it, so Back lands
        // on the view before the typing started.
        TableQuery.Navigate(Navigation, AddressOf(next), replace && _typing);

        _typing = replace;

        await LoadAsync();
    }

    protected TView FirstPage(TView view)
    {
        var (_, limit, sort, descending) = Paging(view);

        return Repaged(view, 0, limit, sort, descending);
    }

    protected Task GoToPageAsync(int page)
    {
        var (_, limit, sort, descending) = Paging(View);

        return MoveAsync(Repaged(View, TableQuery.Offset(page, limit), limit, sort, descending), replace: false);
    }

    protected Task ResizeAsync(int size)
    {
        var (_, _, sort, descending) = Paging(View);

        return MoveAsync(Repaged(View, 0, size, sort, descending), replace: false);
    }

    protected Task SortByAsync(TColumn column)
    {
        var (_, limit, sort, descending) = Paging(View);

        var reversed = EqualityComparer<TColumn>.Default.Equals(sort, column) && !descending;

        return MoveAsync(Repaged(View, 0, limit, column, reversed), replace: false);
    }

    protected Func<Task> SortHandler(TColumn column) => () => SortByAsync(column);

    protected string SortState(TColumn column)
    {
        var (_, _, sort, descending) = Paging(View);

        return SortHeading.State(EqualityComparer<TColumn>.Default.Equals(sort, column), descending);
    }

    protected IconName SortGlyph(TColumn column)
    {
        var (_, _, sort, descending) = Paging(View);

        return SortHeading.Glyph(EqualityComparer<TColumn>.Default.Equals(sort, column), descending);
    }

    private bool DirectionByDefault(TColumn column) =>
        EqualityComparer<TColumn>.Default.Equals(column, DefaultSort) && DefaultDescending;

    private TView ViewFromAddress()
    {
        var size = TableQuery.Size(SizeParameter);
        var sort = TableQuery.Sort(SortParameter, DefaultSort, Sortable);

        return Compose(
            TableQuery.Offset(TableQuery.Page(PageParameter), size),
            size,
            sort,
            TableQuery.Direction(DescendingParameter, DirectionByDefault(sort)));
    }

    private Dictionary<string, object?> AddressOf(TView view)
    {
        var (offset, limit, sort, descending) = Paging(view);

        var address = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [TableQuery.PageName] = TableQuery.PageValue(TableQuery.PageOf(offset, limit)),
            [TableQuery.SizeName] = TableQuery.SizeValue(limit),
            [TableQuery.SortName] = TableQuery.SortValue(sort, DefaultSort),
            [TableQuery.DescendingName] = TableQuery.DirectionValue(descending, DirectionByDefault(sort)),
        };

        AddFilters(view, address);

        return address;
    }
}
