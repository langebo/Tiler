using System.Diagnostics;
using Tiler.Backends.Wayland;
using Tiler.Engine;
using Xunit;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.Tests;

/// <summary>
/// The eviction test launches, kills and relaunches a bus of its own, so it needs the `dbus-daemon`
/// binary even when the live user bus is usable (the DbusFact pattern, xunit 2 has no runtime skip).
/// </summary>
public sealed class PrivateBusFactAttribute : FactAttribute
{
    public PrivateBusFactAttribute()
    {
        Skip = HelperBus.SkipReason ?? (HelperBus.FindOnPath("dbus-daemon") is null
            ? "no `dbus-daemon` on PATH to launch a private bus"
            : null);
    }
}

[Collection(HelperBusCollection.Name)]
public sealed class WaylandBackendTests(HelperBusFixture bus)
{
    private const string WINDOWS_JSON = """
        [
          {"id": 7, "title": "browser", "focused": false, "monitor": 0, "x": 0, "y": 32, "width": 960, "height": 1168},
          {"id": 9, "title": "terminal", "focused": true, "monitor": 1, "x": 1920, "y": 32, "width": 960, "height": 1168}
        ]
        """;

    private const string MONITORS_JSON = """
        [
          {"id": 0, "x": 0, "y": 0, "width": 1920, "height": 1200, "workX": 0, "workY": 32, "workW": 1920, "workH": 1168, "name": "eDP-1"},
          {"id": 1, "x": 1920, "y": 0, "width": 1920, "height": 1200, "workX": 1920, "workY": 32, "workW": 1920, "workH": 1168, "name": "HDMI-1"}
        ]
        """;

    [Fact]
    public void Name_IsWayland() => Assert.Equal("wayland", new WaylandBackend().Name);

    [DbusFact]
    public async Task JsonShapes_RoundTripThroughWire_Monitors()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.MonitorsJson = MONITORS_JSON;

        var monitors = await new WaylandBackend(bus.Address).GetMonitorsAsync();

        Assert.Equal(new[]
        {
            new Monitor(0, 0, 0, 1920, 1200, 0, 32, 1920, 1168, "eDP-1"),
            new Monitor(1, 1920, 0, 1920, 1200, 1920, 32, 1920, 1168, "HDMI-1"),
        }, monitors);
    }

    [DbusFact]
    public async Task JsonShapes_RoundTripThroughWire_FocusAndApply()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.WindowsJson = WINDOWS_JSON;
        var backend = new WaylandBackend(bus.Address);

        var focus = await backend.GetFocusedWindowAsync();

        Assert.Equal(new FocusResult(9, "terminal", 1, 1920, 32, 960, 1168), focus);
        await backend.ApplyRectangleAsync(focus!.WindowId, new TileRect(1920, 32, 960, 1168));
        Assert.Equal((9u, 1920, 32, 960u, 1168u), Assert.Single(stub.Applied));
    }

    [DbusFact]
    public async Task HelperAbsent_ThrowsHelperUnavailableWithRemediation()
    {
        var error = await Assert.ThrowsAsync<HelperUnavailable>(
            () => new WaylandBackend(bus.Address).GetFocusedWindowAsync());

        Assert.Equal(3, error.ExitCode);
        Assert.Equal("dev.blange.Tiler", error.BusName);
        Assert.Contains("run `tiler install-helper`; after install a shell restart may be required", error.Detail);
    }

    /// <summary>
    /// Doctor's no-arg gather builds a fresh backend every 5 s refresh; sharing the connection
    /// process-wide is what keeps that refresh from leaking a socket and a broker peer per tick.
    /// </summary>
    [DbusFact]
    public async Task SecondBackendOnTheSameAddress_ReusesTheProcessConnection()
    {
        var first = new WaylandBackend(bus.Address);
        var second = new WaylandBackend(bus.Address);

        await first.CheckAsync();
        await second.CheckAsync();

        Assert.NotNull(first.Connection);
        Assert.Same(first.Connection, second.Connection);
    }

    /// <summary>
    /// The dialog refreshes every 5 s through a per-tick backend, so the cached connection is the
    /// only thing carrying the bus between ticks: after a session-bus restart a dead cached socket
    /// would keep every later refresh reading "name unowned" (red, "run `tiler install-helper`")
    /// until the app restarted. Only a bus this test started is a bus it may kill.
    /// </summary>
    [PrivateBusFact]
    public async Task DeadCachedConnection_IsDroppedAndReconnected()
    {
        var daemon = HelperBus.FindOnPath("dbus-daemon")!;
        var socketPath = Path.Combine(Path.GetTempPath(), $"tiler-test-bus-{Environment.ProcessId}-eviction");
        var bus = HelperBus.LaunchPrivateBus(daemon, socketPath);
        Assert.Null(bus.Reason);
        try
        {
            var backend = new WaylandBackend(bus.Address!);
            await backend.CheckAsync();
            var dead = backend.Connection;
            Assert.NotNull(dead);

            Kill(bus.Pid);
            Assert.NotNull(await dead.DisconnectedAsync().WaitAsync(TimeSpan.FromSeconds(5)));

            // The call that meets the dead socket evicts it; without eviction this still hands it back.
            var afterDeath = new WaylandBackend(bus.Address!);
            await afterDeath.CheckAsync();
            Assert.Null(afterDeath.Connection);

            // Same address, new daemon: the next call has to reconnect on its own.
            File.Delete(socketPath);
            var restarted = HelperBus.LaunchPrivateBus(daemon, socketPath);
            Assert.Null(restarted.Reason);
            try
            {
                var healed = new WaylandBackend(bus.Address!);
                await healed.CheckAsync();

                Assert.NotNull(healed.Connection);
                Assert.NotSame(dead, healed.Connection);
            }
            finally
            {
                Kill(restarted.Pid);
            }
        }
        finally
        {
            Kill(bus.Pid);
        }
    }

    private static void Kill(int pid)
    {
        try
        {
            Process.GetProcessById(pid).Kill();
        }
        catch (ArgumentException)
        {
            // Already gone; killing twice is how both exits reach here.
        }
    }

    /// <summary>
    /// In-process only: AC2's 150 ms budget for the helper-absent path, measured against the
    /// shared process connection. Whole-process spawn time is not claimed here.
    /// </summary>
    [DbusFact]
    public async Task HelperAbsent_FailurePathP95Under150ms()
    {
        var samples = new List<double>(20);
        var failures = 0;
        for (var round = 0; round < 20; round++)
        {
            var start = Stopwatch.GetTimestamp();
            try
            {
                await new WaylandBackend(bus.Address).GetFocusedWindowAsync();
            }
            catch (HelperUnavailable)
            {
                failures++;
            }

            samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
        Assert.Equal(20, failures);
        Assert.True(p95 < 150, $"helper-absent p95 was {p95:F1} ms, budget 150 ms");
    }

    /// <summary>
    /// A stale helper still tiles: the backend only knows the wire. The mismatch warning moved to
    /// <see cref="HelperUpgrade"/> (see HelperUpgradeTests), which is the one place that also knows
    /// whether consent allows a re-extract.
    /// </summary>
    [DbusFact]
    public async Task StaleVersion_StillTilesWithoutReporting()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "0.9.0";

        await new WaylandBackend(bus.Address).ApplyRectangleAsync(42, new TileRect(0, 32, 960, 1168));

        Assert.Equal((42u, 0, 32, 960u, 1168u), Assert.Single(stub.Applied));
    }
}
