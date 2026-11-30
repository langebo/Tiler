using Tiler.Engine;
using Xunit;

namespace Tiler.X11.Tests;

/// <summary>
/// Multi-monitor geometry end to end: the shipping CLI tiles a window focused on either of two
/// monitors on its own monitor, in screen-absolute coordinates. The screen is one 4480x1440
/// Xvfb with RANDR disabled and the monitor list seeded as EWMH properties, so the run goes
/// through the shipped `_NET_LIST_OF_MONITORS` fallback (`architecture/backends.md`); expected
/// rects are hardcoded rather than computed from the backend that produced them.
/// </summary>
public sealed class X11MultiMonitorTests
{
    // Monitor 1 is the 1920x1080 panel at the origin, monitor 2 the 2560x1440 one to its right;
    // the screen is wide enough for both so a stale-state run is not just an off-screen window.
    private static readonly TileRect Monitor1 = new(0, 0, 1920, 1080);
    private static readonly TileRect Monitor2 = new(1920, 0, 2560, 1440);

    [XvfbFact]
    public void FocusedOnMonitor1TilesOnMonitor1()
    {
        using var display = new CliDisplay(4480, 1440,
            monitors: [Monitor1, Monitor2], workArea: new TileRect(0, 32, 1920, 1048));
        var window = display.CreateFocusedWindow(800, 400, 400, 300);

        var run = Run(display, "right-half");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.Equal("", run.StandardError);
        // Monitor 1's work area (32px top bar) cut in half, in screen coordinates.
        Assert.Equal(new TileRect(960, 32, 960, 1048), display.Wire.Geometry(window));
    }

    [XvfbFact]
    public void FocusedOnMonitor2FullExcludesTopBar()
    {
        // Monitor 2 listed first: the fallback gives `_NET_WORKAREA` to the first monitor only
        // (architecture/backends.md), which is the one way a bare Xvfb can carry a work area on
        // the offset monitor.
        using var display = new CliDisplay(4480, 1440,
            monitors: [Monitor2, Monitor1], workArea: new TileRect(1920, 32, 2560, 1408));
        var window = display.CreateFocusedWindow(2500, 500, 400, 300);

        var full = Run(display, "full");

        Assert.Equal(0, full.ExitCode);
        Assert.Equal("", full.StandardOutput);
        Assert.Equal("", full.StandardError);
        // The top bar is excluded: 1440 - 32, and the origin is monitor 2's, not the screen's.
        Assert.Equal(new TileRect(1920, 32, 2560, 1408), display.Wire.Geometry(window));

        var leftHalf = Run(display, "left-half");

        Assert.Equal(0, leftHalf.ExitCode);
        Assert.Equal("", leftHalf.StandardError);
        Assert.Equal(new TileRect(1920, 32, 1280, 1408), display.Wire.Geometry(window));
    }

    [XvfbFact]
    public void CenterPointBeatsTopLeftCornerOnTheBoundary()
    {
        using var display = new CliDisplay(4480, 1440, monitors: [Monitor1, Monitor2]);
        // Straddles x=1920: the corner is on monitor 1, the center (2000, 250) on monitor 2.
        var window = display.CreateFocusedWindow(1700, 100, 600, 300);

        var run = Run(display, "full");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardError);
        // Rule 1 picks monitor 2; the corner rule would have landed on monitor 1's rect.
        Assert.Equal(Monitor2, display.Wire.Geometry(window));
    }

    [XvfbFact]
    public void CenterInTheGapFallsBackToTheCornerMonitor()
    {
        using var display = new CliDisplay(4480, 1440,
            monitors: [Monitor1, new TileRect(2000, 0, 2560, 1440)]);
        // Center x=1950 sits in the 1920-2000 gap; the corner (1900, 100) is on monitor 1.
        var window = display.CreateFocusedWindow(1900, 100, 100, 300);

        var run = Run(display, "full");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardError);
        Assert.Equal(Monitor1, display.Wire.Geometry(window));
    }

    [XvfbFact]
    public void WindowOutsideEveryMonitorExitsFive()
    {
        using var display = new CliDisplay(4480, 1440,
            monitors: [Monitor1, new TileRect(2000, 0, 2560, 1440)]);
        display.CreateFocusedWindow(1940, 100, 20, 300);

        var run = Run(display, "full");

        Assert.Equal(5, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.Contains("monitor state is inconsistent", run.StandardError);
    }

    [XvfbFact]
    public void FocusOnRemovedMonitorExitsFive()
    {
        using var display = new CliDisplay(4480, 1440, monitors: [Monitor1, Monitor2]);
        display.CreateFocusedWindow(2500, 500, 400, 300);

        // The "unplug": geometry is resolved per invocation, so re-seeding the list is the whole
        // reconnect — monitor 2 is gone while the focused window still sits on it.
        display.Wire.SetCardinals(display.Wire.Root, "_NET_LIST_OF_MONITORS", "CARDINAL", 0, 0, 1920, 1080);

        var run = Run(display, "full");

        Assert.Equal(5, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.Contains("monitor state is inconsistent", run.StandardError);
        // The shipped detail names the window that went stale and what is reported now.
        Assert.Contains("at x=2500 y=500 400x300", run.StandardError);
        Assert.Contains("is on none of the 1 reported monitor(s)", run.StandardError);
    }

    private static CliRunResult Run(CliDisplay display, params string[] arguments) =>
        CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = display.Name, ["XDG_SESSION_TYPE"] = "x11" },
            arguments);
}
