using Tiler.Backends;
using Tiler.Engine;

namespace Tiler;

public static class Repositioner
{
    // The backend reports monitors + focus, the calculator owns the math, the backend applies the
    // rectangle — the route for both sessions since WaylandBackend arrived in TL-204.
    public static async Task RepositionFocusedWindowAsync(IWindowBackend backend, Position position, bool verbose, bool dryRun = false)
    {
        var monitors = await backend.GetMonitorsAsync().ConfigureAwait(false);
        var focused = await backend.GetFocusedWindowAsync().ConfigureAwait(false)
            ?? throw new NoFocusedWindow(backend.Name);
        var monitor = monitors.FirstOrDefault(candidate => candidate.Id == focused.MonitorId)
            ?? throw new MonitorStateStale(
                $"focused window {focused.WindowId} reports monitor {focused.MonitorId}, which this connection no longer lists");

        // MonitorTooSmall (exit 4) comes out of the calculator; the whole path throws typed errors.
        var target = TileCalculator.Calculate(monitor, position);
        if (verbose || dryRun)
        {
            await Console.Error.WriteLineAsync(
                $"tiler: backend {backend.Name}: {position} -> x={target.X} y={target.Y} {target.Width}x{target.Height}").ConfigureAwait(false);
        }

        if (dryRun)
        {
            return;
        }

        // Rule 3: re-applying the position the window already has is a no-op, not an apply.
        if (TileCalculator.IsAtRect(new TileRect(focused.X, focused.Y, focused.Width, focused.Height), target))
        {
            return;
        }

        await backend.ApplyRectangleAsync(focused.WindowId, target).ConfigureAwait(false);
    }
}
