using Microsoft.AspNetCore.Components;

namespace DriveTrack.Web.Components.Shared.Screens;

// The token source is cancelled on teardown but deliberately never disposed: a continuation that
// resumes later must read a cancelled token (which ComponentBase unwinds quietly), not a disposed
// source (ObjectDisposedException reaches the renderer and kills the circuit). Not disposing costs
// nothing: no wait handle or linked registrations are ever used.
public abstract class CircuitScopedComponent : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();

    protected internal CancellationToken CircuitToken => _cancellation.Token;

    // Silences any cancellation once teardown has begun. Deliberately not matched against
    // CircuitToken: new OperationCanceledException() carries CancellationToken.None. A cancellation
    // while the screen is alive (e.g. an outbound timeout) is still reported.
    protected internal bool Reports(Exception failure) =>
        failure is not OperationCanceledException || !CircuitToken.IsCancellationRequested;

    public void Dispose()
    {
        // Cancelled, never disposed (see above).
        _cancellation.Cancel();
        GC.SuppressFinalize(this);
    }
}
