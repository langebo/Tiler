using Tiler.Backends.X11;
using Tiler.Engine;
using Xunit;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.X11.Tests;

/// <summary>
/// Per-monitor work areas on a multi-head screen: RANDR reports geometry only, so each monitor's
/// work area is its own rect clipped to the screen-wide `_NET_WORKAREA`. Pinned without a second
/// RandR monitor, which a bare Xvfb cannot be given (`RRSetMonitor` is rejected — backends.md).
/// </summary>
public sealed class X11MonitorWorkAreaTests
{
    // 3840x1080 with a 32px top bar across the screen, as two 1920-wide monitors side by side.
    private static readonly TileRect ScreenWorkArea = new(0, 32, 3840, 1048);

    private static readonly IReadOnlyList<(uint Id, string Name, TileRect Geometry)> TwoMonitors =
    [
        (1, "left", new TileRect(0, 0, 1920, 1080)),
        (2, "right", new TileRect(1920, 0, 1920, 1080)),
    ];

    [Fact]
    public void EveryMonitorIsClippedToTheScreenWideWorkArea()
    {
        var monitors = X11Backend.MonitorsFromRandRGeometry(TwoMonitors, ScreenWorkArea);

        Assert.Equal(2, monitors.Count);
        Assert.Equal(new TileRect(0, 32, 1920, 1048), WorkRect(monitors[0]));
        Assert.Equal(new TileRect(1920, 32, 1920, 1048), WorkRect(monitors[1]));
    }

    [Fact]
    public void TheSamePositionResolvesToScreenAbsoluteRectsOnEachMonitor()
    {
        var monitors = X11Backend.MonitorsFromRandRGeometry(TwoMonitors, ScreenWorkArea);

        // The calculator is the oracle for the rect a tile covers: same position, same monitor
        // work area shape, but screen-absolute coordinates — the second monitor's are offset.
        Assert.Equal(new TileRect(960, 32, 960, 1048), TileCalculator.Calculate(monitors[0], Position.RightHalf));
        Assert.Equal(new TileRect(2880, 32, 960, 1048), TileCalculator.Calculate(monitors[1], Position.RightHalf));
    }

    private static TileRect WorkRect(Monitor monitor) =>
        new(monitor.WorkX, monitor.WorkY, monitor.WorkWidth, monitor.WorkHeight);
}
