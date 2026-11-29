using System.Text.Json;
using Tiler.Backends;
using Tiler.DBus;
using Tmds.DBus.Protocol;
using Tmds.DBus.SourceGenerator;
using Tiler.Engine;

namespace Tiler;

public static class Repositioner
{
    private const string SERVICE_NAME = "org.gnome.Shell";
    private const string OBJECT_PATH = "/org/gnome/Shell/Extensions/Windows";
    private const int GNOME_MENU_HEIGHT = 32;
    private const int VISIBLE_SCREEN_HEIGHT = 1600 - GNOME_MENU_HEIGHT;
    private const int SCREEN_WIDTH = 3840;

    internal record PositionInfo(int X, uint Width);

    // Engine route (TL-203): the backend reports monitors + focus, the calculator owns the math,
    // the backend applies the rectangle. Used by the X11 session; the D-Bus call below stays as
    // the Wayland path until TL-205 brings WaylandBackend.
    public static async Task RepositionFocusedWindowAsync(IWindowBackend backend, Position position, bool verbose)
    {
        var monitors = await backend.GetMonitorsAsync().ConfigureAwait(false);
        var focused = await backend.GetFocusedWindowAsync().ConfigureAwait(false)
            ?? throw new NoFocusedWindow(backend.Name);
        var monitor = monitors.FirstOrDefault(candidate => candidate.Id == focused.MonitorId)
            ?? throw new MonitorStateStale(
                $"focused window {focused.WindowId} reports monitor {focused.MonitorId}, which this connection no longer lists");

        // MonitorTooSmall (exit 4) comes out of the calculator; the whole path throws typed errors.
        var target = TileCalculator.Calculate(monitor, position);
        if (verbose)
        {
            await Console.Error.WriteLineAsync(
                $"tiler: backend {backend.Name}: {position} -> x={target.X} y={target.Y} {target.Width}x{target.Height}").ConfigureAwait(false);
        }

        // Rule 3: re-applying the position the window already has is a no-op, not an apply.
        if (TileCalculator.IsAtRect(new TileRect(focused.X, focused.Y, focused.Width, focused.Height), target))
        {
            return;
        }

        await backend.ApplyRectangleAsync(focused.WindowId, target).ConfigureAwait(false);
    }

    public static async Task RepositionFocusedWindowAsync(Position position)
    {
        var windowManager = new OrgGnomeShellExtensionsWindows(Connection.Session, SERVICE_NAME, OBJECT_PATH);
        var windowsJson = await windowManager.ListAsync().ConfigureAwait(false);

        var windows = JsonSerializer.Deserialize(windowsJson, DbusJsonContext.Default.IEnumerableWindowInfo);

        if (windows is not null && windows.Any(w => w.IsFocused))
        {
            var focusedWindow = windows.First(w => w.IsFocused);
            var positionInfo = CalculatePosition(position);
            await windowManager.MoveResizeAsync(focusedWindow.WindowId, positionInfo.X, GNOME_MENU_HEIGHT, positionInfo.Width, VISIBLE_SCREEN_HEIGHT).ConfigureAwait(false);
        }
    }

    internal static PositionInfo CalculatePosition(Position position) => position switch
    {
        Position.Full => new(0, SCREEN_WIDTH),
        Position.LeftHalf => new(0, SCREEN_WIDTH / 2),
        Position.MiddleHalf => new(SCREEN_WIDTH / 4, SCREEN_WIDTH / 2),
        Position.RightHalf => new(SCREEN_WIDTH / 2, SCREEN_WIDTH / 2),
        Position.LeftThird => new(0, SCREEN_WIDTH / 3),
        Position.MiddleThird => new(SCREEN_WIDTH / 3, SCREEN_WIDTH / 3),
        Position.RightThird => new((int)(SCREEN_WIDTH / 1.5), SCREEN_WIDTH / 3),
        Position.LeftTwoThirds => new(0, (int)(SCREEN_WIDTH / 1.5)),
        Position.RightTwoThirds => new(SCREEN_WIDTH / 3, (int)(SCREEN_WIDTH / 1.5)),
        Position.LeftQuarter => new(0, SCREEN_WIDTH / 4),
        Position.RightQuarter => new((int)(SCREEN_WIDTH * 0.75), SCREEN_WIDTH / 4),
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };
}