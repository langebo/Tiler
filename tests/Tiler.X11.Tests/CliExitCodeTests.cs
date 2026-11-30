using Tiler.Backends.X11;
using Tiler.Engine;
using Xunit;

namespace Tiler.X11.Tests;

/// <summary>
/// The CLI surface from docs/features/cli.md, proven the way a keybinding sees it: exit codes,
/// silence on success, and one diagnostic line on stderr. Every run is a real process against a
/// private Xvfb, and every tile is read back off the X server.
/// </summary>
public sealed class CliExitCodeTests
{
    [XvfbTheory]
    [InlineData("full", Position.Full)]
    [InlineData("left-half", Position.LeftHalf)]
    [InlineData("middle-half", Position.MiddleHalf)]
    [InlineData("right-half", Position.RightHalf)]
    [InlineData("left-third", Position.LeftThird)]
    [InlineData("middle-third", Position.MiddleThird)]
    [InlineData("right-third", Position.RightThird)]
    [InlineData("left-two-thirds", Position.LeftTwoThirds)]
    [InlineData("right-two-thirds", Position.RightTwoThirds)]
    [InlineData("left-quarter", Position.LeftQuarter)]
    [InlineData("right-quarter", Position.RightQuarter)]
    public async Task EveryPositionExitsZeroSilentlyAndLandsOnTheCalculatorRect(string token, Position position)
    {
        using var display = new CliDisplay();
        var window = display.CreateFocusedWindow();
        var expected = await ExpectedTileAsync(display, position);

        var run = Run(display, token);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.Equal("", run.StandardError);
        Assert.Equal(expected, display.Wire.Geometry(window));
    }

    [XvfbTheory]
    [InlineData("left-half")]
    [InlineData("LEFT_HALF")]
    [InlineData("LeftHalf")]
    public void PositionCasingVariantsAllResolve(string token)
    {
        using var display = new CliDisplay();
        display.CreateFocusedWindow();

        var run = Run(display, token);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardError);
    }

    [XvfbFact]
    public void UnknownPositionExitsOneWithThePositionListAndNoHelpDump()
    {
        using var display = new CliDisplay();

        var run = Run(display, "nonsense");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.All(PositionParser.KebabNames, name => Assert.Contains(name, run.StandardError));
        // One `tiler:` line, not CommandLineParser's help dump.
        Assert.Single(run.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [XvfbFact]
    public void NoArgumentsExitsOneWithThePositionList()
    {
        using var display = new CliDisplay();

        var run = Run(display);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.All(PositionParser.KebabNames, name => Assert.Contains(name, run.StandardError));
    }

    [XvfbFact]
    public void VerboseWritesOneRectLineToStderrOnly()
    {
        using var display = new CliDisplay();
        display.CreateFocusedWindow();

        var run = Run(display, "left-half", "--verbose");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        var line = Assert.Single(run.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("LeftHalf", line);
        Assert.Contains("->", line);
    }

    [XvfbFact]
    public void DryRunPrintsTheRectAndChangesNothing()
    {
        using var display = new CliDisplay();
        var window = display.CreateFocusedWindow();
        var before = display.Wire.Geometry(window);

        var run = Run(display, "left-half", "--dry-run");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        var line = Assert.Single(run.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("LeftHalf", line);
        Assert.Equal(before, display.Wire.Geometry(window));
    }

    [XvfbFact]
    public void NoFocusedWindowExitsTwo()
    {
        using var display = new CliDisplay();
        display.Windows.SetActiveWindow(0);

        var run = Run(display, "full");

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("no focused window", run.StandardError);
    }

    [XvfbFact]
    public void NoDisplayExitsThreeWithTheRemediation()
    {
        using var display = new CliDisplay();

        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = null, ["XDG_SESSION_TYPE"] = "x11" },
            "full");

        Assert.Equal(3, run.ExitCode);
        Assert.Contains("run tiler inside an X11 session", run.StandardError);
    }

    [XvfbFact]
    public void PositionTooLargeForTheMonitorExitsFour()
    {
        using var display = new CliDisplay(200, 200);
        display.CreateFocusedWindow(10, 10, 100, 80);

        var run = Run(display, "left-quarter");

        Assert.Equal(4, run.ExitCode);
        Assert.Contains("monitor too small for this position", run.StandardError);
    }

    [XvfbFact]
    public void WindowOnNoReportedMonitorExitsFive()
    {
        // RANDR off, and the EWMH monitor list deliberately does not cover the window: the
        // documented stale-state row (runtime-geometry.md ## Failure modes).
        using var display = new CliDisplay(randrDisabled: true);
        display.Wire.SetCardinals(display.Wire.Root, "_NET_LIST_OF_MONITORS", "CARDINAL", 0, 0, 640, 512);
        display.CreateFocusedWindow(800, 600, 100, 80);

        var run = Run(display, "full");

        Assert.Equal(5, run.ExitCode);
        Assert.Contains("monitor state is inconsistent", run.StandardError);
    }

    [XvfbFact]
    public void DestroyedActiveWindowExitsFour()
    {
        using var display = new CliDisplay();
        var window = display.CreateFocusedWindow();
        display.Windows.Destroy(window);

        var run = Run(display, "full");

        Assert.Equal(4, run.ExitCode);
        Assert.Contains("window not tileable", run.StandardError);
    }

    [XvfbFact]
    public void UnsetSessionTypeExitsSix()
    {
        using var display = new CliDisplay();

        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = display.Name, ["XDG_SESSION_TYPE"] = null },
            "full");

        Assert.Equal(6, run.ExitCode);
        Assert.Contains("set XDG_SESSION_TYPE", run.StandardError);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("--version")]
    public void HelpAndVersionExitZeroWithoutASession(string option)
    {
        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = null, ["XDG_SESSION_TYPE"] = null },
            option);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
        Assert.NotEmpty(run.StandardError);
    }

    private static CliRunResult Run(CliDisplay display, params string[] arguments) =>
        CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = display.Name, ["XDG_SESSION_TYPE"] = "x11" },
            arguments);

    // The rect the CLI must land on, computed from the same server's monitors and focus.
    private static async Task<TileRect> ExpectedTileAsync(CliDisplay display, Position position)
    {
        var backend = new X11Backend(wire: display.Wire);
        var focused = await backend.GetFocusedWindowAsync();
        Assert.NotNull(focused);
        var monitors = await backend.GetMonitorsAsync();
        return TileCalculator.Calculate(monitors.Single(monitor => monitor.Id == focused.MonitorId), position);
    }

    private sealed class CliDisplay : IDisposable
    {
        private readonly XvfbServer _server;

        public CliDisplay(int width = 1280, int height = 1024, bool randrDisabled = false)
        {
            _server = XvfbServer.Start(width, height, randrDisabled ? ["-extension", "RANDR"] : []);
            Wire = TestDisplay.Open(_server.Display);
            Windows = new X11Windows(Wire);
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
}
