using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Web.Components.Failures;

namespace DriveTrack.Web.Components.Shared.Display;

// Framework-free so its decisions can be tested directly (static renders dispatch no events). Public
// only because DtLocationPicker takes it as a parameter. The search port is passed to RunAsync so a
// form can construct this without services.
public sealed class PlaceSearch(Action<MapLocation> assign)
{
    public string? Query { get; set; }

    public IReadOnlyList<PlaceMatch> Matches { get; private set; } = [];

    public bool IsBusy { get; private set; }

    public bool HasSearched { get; private set; }

    // This box's own sink, so a search can never erase the form's submit refusal or the other box's.
    public IReadOnlyList<ScreenFailure> Failures { get; private set; } = [];

    // Excludes refusals, which also empty Matches, so the banner and this line don't both speak.
    public bool FoundNothing => HasSearched && Matches.Count == 0 && Failures.Count == 0;

    public async Task RunAsync(
        Func<SearchPlacesQuery, CancellationToken, Task<IReadOnlyList<PlaceMatch>>> search,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);

        IsBusy = true;

        try
        {
            Matches = await search(new SearchPlacesQuery(Query), cancellationToken);

            Failures = [];
        }
        catch (DriveTrackException failure)
        {
            Matches = [];
            Failures = FailureKeys.For(failure);
        }
        finally
        {
            HasSearched = true;
            IsBusy = false;
        }
    }

    public void Choose(PlaceMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);

        // DtMap re-centres when its Value changes, so the map follows the chosen address.
        assign(match.Point);

        Dismiss();
    }

    // Closes the match list without choosing: the list lies over the map, so wanting none of it must
    // not leave the map covered. A refusal stays, since it is about the query, not the list.
    public void Dismiss()
    {
        Matches = [];
        HasSearched = false;
    }
}
