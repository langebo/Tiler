using Tiler.Backends.X11;
using Tiler.Engine;
using Xunit;

namespace Tiler.X11.Tests;

/// <summary>
/// The X11 capability surface from docs/architecture/backends.md against the display in
/// $DISPLAY (CI: xvfb-run), through the shipping X11Backend. Assertions read the values back
/// with xwininfo/xrandr where the backend cannot vouch for itself; the EWMH fake from the
/// testing seams stands in for a WM.
/// </summary>
public sealed class X11BackendTests : IDisposable
{
    private readonly X11Wire? _wire;
    private readonly X11Backend? _backend;
    private readonly X11Windows? _windows;

    public X11BackendTests()
    {
        if (Environment.GetEnvironmentVariable("DISPLAY") is null)
        {
            return;
        }

        _wire = TestDisplay.Open();
        _backend = new X11Backend(wire: _wire);
        _windows = new X11Windows(_wire);
        ClearRootProperties();
    }

    // A previous test class or a stray WM on the display must not leak EWMH state into this one.
    public void Dispose()
    {
        if (_wire is not null)
        {
            ClearRootProperties();
        }

        _windows?.Dispose();
        _wire?.Dispose();
    }

    [X11Fact]
    public async Task FocusReadsNetActiveWindowAndReportsNoneWhenItIsUnset()
    {
        var window = Windows.CreatePlain(80, 60, 640, 480);
        Windows.SetTitle(window, "TL-105 CSD window");

        Windows.SetActiveWindow(0);
        Assert.Null(await Backend.GetFocusedWindowAsync());

        Windows.SetActiveWindow(window);
        var focused = await Backend.GetFocusedWindowAsync();
        Assert.NotNull(focused);
        Assert.Equal((ulong)window, focused.WindowId);
        Assert.Equal("TL-105 CSD window", focused.Title);
        Assert.Equal(new TileRect(80, 60, 640, 480), new TileRect(focused.X, focused.Y, focused.Width, focused.Height));
        Assert.Contains(await Backend.GetMonitorsAsync(), monitor => monitor.Id == focused.MonitorId);
    }

    // A destroyed client leaves its id in _NET_ACTIVE_WINDOW: the property outlives the window.
    // libX11's default error handler would exit(1) inside the geometry read, before the typed
    // error can be rendered (cli.md: exit 1 is parser-error only).
    [X11Fact]
    public async Task ActiveWindowNamingADestroyedWindowIsReportedAsWindowGone()
    {
        var window = Windows.CreatePlain(80, 60, 640, 480);
        Windows.SetActiveWindow(window);
        Windows.Destroy(window);

        var error = await Assert.ThrowsAsync<WindowNotTileable>(() => Backend.GetFocusedWindowAsync());
        Assert.Equal((ulong)window, error.WindowId);
        Assert.Equal(4, error.ExitCode);
        // One `tiler: <headline>: <detail>` line, not an Xlib dump.
        Assert.DoesNotContain('\n', error.Message);
    }

    [X11Fact]
    public void CsdWindowGeometryMatchesXwininfo()
    {
        var window = Windows.CreatePlain(120, 80, 500, 400);

        var rect = Backend.GetClientRect((ulong)window);
        Assert.Equal(new TileRect(120, 80, 500, 400), rect);
        // No frame to derive: a CSD window tiles by its own geometry.
        Assert.Equal((120, 80), Backend.GetFrameOrigin((ulong)window));

        var oracle = X11Oracles.Xwininfo((ulong)window, Wire.DisplayName);
        Assert.Equal(oracle.X, rect.X);
        Assert.Equal(oracle.Y, rect.Y);
        Assert.Equal(oracle.Width, rect.Width);
        Assert.Equal(oracle.Height, rect.Height);
        Assert.Equal(0, oracle.BorderWidth);
    }

    [X11Fact]
    public void FramedWindowDerivesClientAreaFromFrameOriginAndFrameExtents()
    {
        var (frame, client) = Windows.CreateFramed(200, 150, 600, 400, left: 4, top: 20, right: 6, bottom: 8);

        // The fixture put the client at (200+4, 150+20) inside its frame.
        var rect = Backend.GetClientRect((ulong)client);
        Assert.Equal(new TileRect(204, 170, 600, 400), rect);
        Assert.Equal((200, 150), Backend.GetFrameOrigin((ulong)client));
        Assert.Equal(frame, Wire.Parent(client));
        Assert.Equal(new long[] { 4, 20, 6, 8 }, Backend.GetFrameExtents((ulong)client));

        var oracle = X11Oracles.Xwininfo((ulong)client, Wire.DisplayName);
        Assert.Equal(oracle.X, rect.X);
        Assert.Equal(oracle.Y, rect.Y);
        Assert.Equal(oracle.Width, rect.Width);
        Assert.Equal(oracle.Height, rect.Height);
    }

    [X11Fact]
    public async Task ApplyPlacesTheClientAreaExactlyForCsdAndFramedWindows()
    {
        var requested = new TileRect(320, 240, 800, 600);

        var csd = Windows.CreatePlain(10, 10, 300, 200);
        await Backend.ApplyRectangleAsync((ulong)csd, requested);
        Assert.Equal(requested, Backend.GetClientRect((ulong)csd));

        var (_, framed) = Windows.CreateFramed(50, 50, 300, 200, left: 4, top: 20, right: 6, bottom: 8);
        await Backend.ApplyRectangleAsync((ulong)framed, requested);
        Assert.Equal(requested, Backend.GetClientRect((ulong)framed));
        // The frame moved to the client rect minus its extents, not to the client rect.
        Assert.Equal((requested.X - 4, requested.Y - 20), Backend.GetFrameOrigin((ulong)framed));

        var oracle = X11Oracles.Xwininfo((ulong)framed, Wire.DisplayName);
        Assert.Equal(requested.X, oracle.X);
        Assert.Equal(requested.Y, oracle.Y);
        Assert.Equal(requested.Width, oracle.Width);
        Assert.Equal(requested.Height, oracle.Height);
    }

    [X11Fact]
    public async Task AllElevenPositionsApplyAndReadBackWithinOnePixelForCsdAndFramedWindows()
    {
        var monitor = Assert.Single(await Backend.GetMonitorsAsync());
        var csd = Windows.CreatePlain(10, 10, 300, 200);
        var (_, framed) = Windows.CreateFramed(40, 40, 300, 200, left: 4, top: 20, right: 6, bottom: 8);

        foreach (var position in Enum.GetValues<Position>())
        {
            // The calculator is the oracle for the target: the backend may only apply it.
            var target = TileCalculator.Calculate(monitor, position);
            foreach (var window in new[] { csd, framed })
            {
                await Backend.ApplyRectangleAsync((ulong)window, target);

                AssertWithinOnePixel(target, Backend.GetClientRect((ulong)window), position, window);
                var oracle = X11Oracles.Xwininfo((ulong)window, Wire.DisplayName);
                AssertWithinOnePixel(target, new TileRect(oracle.X, oracle.Y, oracle.Width, oracle.Height), position, window);
            }
        }
    }

    [X11Fact]
    public async Task RandRMonitorsMatchXrandr()
    {
        var monitors = await Backend.GetMonitorsAsync();

        Assert.Equal("randr", Backend.MonitorSource);
        var oracle = X11Oracles.XrandrMonitors(Wire.DisplayName);
        Assert.Equal(oracle.Count, monitors.Count);
        foreach (var reported in oracle)
        {
            var monitor = Assert.Single(monitors, candidate => candidate.Name == reported.Name);
            Assert.Equal(reported.X, monitor.X);
            Assert.Equal(reported.Y, monitor.Y);
            Assert.Equal(reported.Width, monitor.Width);
            Assert.Equal(reported.Height, monitor.Height);
        }
    }

    [X11Fact]
    public async Task RandRWorkAreaIsTheMonitorClippedToNetWorkArea()
    {
        var monitor = Assert.Single(await Backend.GetMonitorsAsync());

        // A top bar: _NET_WORKAREA is the EWMH way to say which pixels a tile may use.
        Wire.SetCardinals(Wire.Root, "_NET_WORKAREA", "CARDINAL", 0, 32, monitor.Width, monitor.Height - 32);

        var clipped = Assert.Single(await Backend.GetMonitorsAsync());
        Assert.Equal(monitor.X, clipped.X);
        Assert.Equal(monitor.Width, clipped.Width);
        Assert.Equal(32, clipped.WorkY);
        Assert.Equal(monitor.Height - 32, clipped.WorkHeight);

        Wire.DeleteProperty(Wire.Root, "_NET_WORKAREA");
    }

    [X11Fact]
    public async Task OverrideRedirectWindowIsNotTileable()
    {
        var popup = Windows.CreateOverrideRedirect(0, 0, 200, 100);

        var error = await Assert.ThrowsAsync<WindowNotTileable>(
            () => Backend.ApplyRectangleAsync((ulong)popup, new TileRect(0, 0, 400, 300)));
        Assert.Equal((ulong)popup, error.WindowId);
        Assert.Equal(4, error.ExitCode);
        // The CLI renders exactly this one line: `tiler: <headline>: <detail>`.
        Assert.Equal($"{error.Headline}: {error.Detail}", error.Message);
        Assert.DoesNotContain('\n', error.Message);
    }

    [X11Fact]
    public async Task FocusFallsBackToTheTopLeftCornerWhenTheCenterIsOffEveryMonitor()
    {
        var monitor = Assert.Single(await Backend.GetMonitorsAsync());

        // Window center past the right edge (1000 + 600/2 = 1300 > 1280), top-left corner still
        // on the monitor: rule 1's failure row targets the corner.
        var overhanging = Windows.CreatePlain(monitor.X + monitor.Width - 280, monitor.Y, 600, 200);
        Windows.SetActiveWindow(overhanging);
        Assert.Equal(monitor.Id, (await Backend.GetFocusedWindowAsync())!.MonitorId);

        // Entirely off every monitor: neither the center nor the corner is contained → exit 5.
        var offscreen = Windows.CreatePlain(monitor.X + monitor.Width * 4, monitor.Y, 200, 200);
        Windows.SetActiveWindow(offscreen);
        var error = await Assert.ThrowsAsync<MonitorStateStale>(() => Backend.GetFocusedWindowAsync());
        Assert.Equal(5, error.ExitCode);
    }

    private X11Wire Wire => _wire!;

    private X11Backend Backend => _backend!;

    private X11Windows Windows => _windows!;

    private static void AssertWithinOnePixel(TileRect expected, TileRect actual, Position position, nint window) =>
        Assert.True(
            Math.Abs(expected.X - actual.X) <= 1 &&
            Math.Abs(expected.Y - actual.Y) <= 1 &&
            Math.Abs(expected.Width - actual.Width) <= 1 &&
            Math.Abs(expected.Height - actual.Height) <= 1,
            $"{position} on 0x{window:x}: expected {expected}, read back {actual}");

    private void ClearRootProperties()
    {
        foreach (var property in new[] { "_NET_ACTIVE_WINDOW", "_NET_WORKAREA", "_NET_LIST_OF_MONITORS" })
        {
            _wire!.DeleteProperty(_wire.Root, property);
        }
    }
}
