using Tiler.Backends.X11;
using Tiler.Engine;

namespace Tiler.X11.Tests;

/// <summary>
/// A private Xvfb plus the EWMH state a window manager would have written: the focus the CLI
/// reads and, optionally, the monitor list it tiles against.
/// </summary>
internal sealed class CliDisplay : IDisposable
{
    private readonly XvfbServer _server;

    /// <param name="monitors">
    /// Seeds `_NET_LIST_OF_MONITORS` (flat x/y/width/height per monitor, first one listed first)
    /// and forces a RANDR-disabled server: the EWMH fallback is the only multi-monitor path a
    /// bare Xvfb can prove (a second RandR monitor is rejected — architecture/backends.md).
    /// </param>
    /// <param name="workArea">Seeds `_NET_WORKAREA`; the fallback gives it to the first monitor only.</param>
    public CliDisplay(int width = 1280, int height = 1024, bool randrDisabled = false,
        IReadOnlyList<TileRect>? monitors = null, TileRect? workArea = null)
    {
        randrDisabled |= monitors is not null || workArea is not null;
        _server = XvfbServer.Start(width, height, randrDisabled ? ["-extension", "RANDR"] : []);
        Wire = TestDisplay.Open(_server.Display);
        Windows = new X11Windows(Wire);

        if (monitors is not null)
        {
            Wire.SetCardinals(Wire.Root, "_NET_LIST_OF_MONITORS", "CARDINAL",
                monitors.SelectMany(monitor => new long[] { monitor.X, monitor.Y, monitor.Width, monitor.Height }).ToArray());
        }

        if (workArea is { } area)
        {
            Wire.SetCardinals(Wire.Root, "_NET_WORKAREA", "CARDINAL", area.X, area.Y, area.Width, area.Height);
        }
    }

    public string Name => _server.Display;

    public X11Wire Wire { get; }

    public X11Windows Windows { get; }

    /// <summary>A plain CSD window, focused the way a WM writes `_NET_ACTIVE_WINDOW`.</summary>
    public nint CreateFocusedWindow(int x = 40, int y = 30, uint width = 400, uint height = 300)
    {
        var window = Windows.CreatePlain(x, y, width, height);
        Windows.SetActiveWindow(window);
        return window;
    }

    public void Dispose()
    {
        Windows.Dispose();
        Wire.Dispose();
        _server.Dispose();
    }
}
