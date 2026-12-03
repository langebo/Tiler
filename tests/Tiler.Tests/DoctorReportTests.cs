using Tiler.Backends;
using Tiler.Config;
using Tiler.DBus;
using Tiler.Engine;
using Tiler.Tests.Config;
using Xunit;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.Tests;

/// <summary>
/// The report `tiler doctor` prints: a fixed line per subsystem with the verdict first, exit 0 when
/// every row is ok and 7 when one is red. The Wayland helper states go through the real bus, with
/// stubs answering for the helper and for the shell's extensions manager.
/// </summary>
[Collection(HelperBusCollection.Name)]
public sealed class DoctorReportTests(HelperBusFixture bus) : IDisposable
{
    private const string STALE_VERSION = "0.9.0";

    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-doctor-").FullName;

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    [DbusFact]
    public async Task AllGreenWayland_ExitsZeroWithSessionBackendMonitorAndHelperRows()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(0, exitCode);
        Assert.Contains("ok   session wayland", report);
        Assert.Contains("ok   backend fake (fake)", report);
        Assert.Contains("ok   monitor eDP-1 1920x1080 at 0,0 work 1920x1048 at 0,32", report);
        Assert.DoesNotContain("red  ", report);
    }

    /// <summary>
    /// AC2: the all-healthy report has to fit one terminal screen, so no subsystem gets filler rows.
    /// Three monitors plus the one unregistered-shortcut remediation is the worst case within the
    /// format.
    /// </summary>
    [DbusFact]
    public async Task AllGreenReport_FitsOneTerminalScreenAtThreeMonitors()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(THREE_MONITORS));

        Assert.Equal(0, exitCode);
        var lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length <= 25, $"{lines.Length} lines:\n{report}");
    }

    [Fact]
    public async Task InstalledViaRow_OnAStockSession_PrintsSystem()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR));

        Assert.Contains("ok   installed via: system", report);
    }

    /// <summary>
    /// A foreign flatpak id still tiles, so the row stays green — it names the mismatch so the
    /// report explains why the shortcuts hold a system command inside a bundle.
    /// </summary>
    [Fact]
    public async Task InstalledViaRow_WithAForeignFlatpakId_AppendsTheMismatch()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null,
            new BackendFactory(wayland: () => BackendWith(ONE_MONITOR)), Config(new FakeGSettings()),
            channel: InstallChannels.Detect("com.other.App", "/app/bin/tiler"));

        Assert.Contains("ok   installed via: system ($FLATPAK_ID=com.other.App, expected dev.blange.tiler)", report);
    }

    [Fact]
    public async Task KeybindingsPartiallyRegistered_PrintsEachPositionWithItsBindingAndCommand()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings()), () => Keybindings(3));

        Assert.Contains("ok   keybinding full: registered <Super><Ctrl>Return — tiler full", report);
        Assert.Contains("ok   keybinding left-half: registered <Super><Ctrl>Left — tiler left-half", report);
        Assert.Contains("ok   keybinding middle-half: registered <Super><Ctrl>bracketright — tiler middle-half", report);
        Assert.Contains("ok   keybinding right-half: missing", report);
        Assert.DoesNotContain("--install-keybindings", report);
    }

    /// <summary>Nothing registered is green and still actionable: the one case with a remediation.</summary>
    [Fact]
    public async Task KeybindingsNoneRegistered_GreenRowsWithTheInstallRemediationOnTheFirst()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings()), () => Keybindings(0));

        Assert.Contains("ok   keybinding full: missing\n  → run `tiler doctor --install-keybindings`", report);
        Assert.Equal(report.IndexOf("--install-keybindings", StringComparison.Ordinal),
            report.LastIndexOf("--install-keybindings", StringComparison.Ordinal));
    }

    /// <summary>
    /// AC1's scripted fixture: one report carrying all four renderings — a registered entry, a
    /// position disabled with an empty binding, a default another shortcut already owns, and a
    /// position that was never registered.
    /// </summary>
    [Fact]
    public async Task KeybindingsFixture_RendersRegisteredDisabledConflictingAndMissing()
    {
        var store = new FakeKeybindingStore();
        var registered = KeybindingManager.PathFor(Position.Full);
        var disabled = KeybindingManager.PathFor(Position.LeftHalf);
        store.SetCustomPaths([registered, disabled]);
        store.SetEntryString(registered, "name", "tiler-full");
        store.SetEntryString(registered, "binding", "<Super><Ctrl>Return");
        store.SetEntryString(registered, "command", "tiler full");
        // keybindings.md ## Lifecycle: disabling a position writes an empty binding, not a removal.
        store.SetEntryString(disabled, "name", "tiler-left-half");
        store.SetEntryString(disabled, "binding", "");
        store.SetEntryString(disabled, "command", "tiler left-half");
        // LeftThird is unlisted and its default is taken by a built-in shortcut.
        store.BuiltIns["switch-applications"] = ["<Super><Ctrl>E"];

        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings()), () => store);

        Assert.Contains("ok   keybinding full: registered <Super><Ctrl>Return — tiler full", report);
        Assert.Contains("ok   keybinding left-half: disabled '' — tiler left-half", report);
        Assert.Contains("ok   keybinding left-third: conflicting <Super><Ctrl>E in use by switch-applications",
            report);
        Assert.Contains("ok   keybinding right-half: missing", report);
        Assert.DoesNotContain("red  keybinding", report);
    }

    /// <summary>
    /// A session without the media-keys schemas can register no shortcut at all, which is exactly
    /// what `--install-keybindings` exits 7 for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeybindingsSchemasMissing_RedRowExitsSeven(bool storePresent)
    {
        var (exitCode, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings()),
            storePresent
                ? () => new FakeKeybindingStore { SchemaInstalled = false }
                : () => null);

        Assert.Equal(7, exitCode);
        Assert.Contains("red  keybindings: GNOME shortcut schemas missing", report);
        Assert.Contains("  → install the GNOME shortcut schemas", report);
    }

    [Fact]
    public async Task ConfigSchemaPresent_GreenRowFollowedByTheEffectiveValues()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings()));

        Assert.Contains("ok   config schema dev.blange.tiler", report);
        Assert.Contains("ok   config enabled-positions " + string.Join(", ", ConfigDefaults.EnabledPositions), report);
        Assert.Contains("ok   config log-level warn", report);
        Assert.Contains("ok   config helper-consent not given, last prompt never", report);
    }

    /// <summary>settings-config.md: `doctor` prints the effective values, not the defaults.</summary>
    [Fact]
    public async Task ConfigRows_PrintTheStoredLogLevelAndConsentState()
    {
        var store = new FakeGSettings();
        store.Values[ConfigDefaults.LogLevelKey] = "debug";
        store.Values[ConfigDefaults.HelperConsentKey] = true;
        store.Values[ConfigDefaults.HelperPromptLastDateKey] = "2026-02-14";

        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR), Config(store));

        Assert.Contains("ok   config log-level debug", report);
        Assert.Contains("ok   config helper-consent given, last prompt 2026-02-14", report);
    }

    /// <summary>
    /// The missing-schema degradation a broken install sees: a red row with the remediation instead
    /// of the stderr warning doctor suppresses, and the built-in defaults behind it.
    /// </summary>
    [Fact]
    public async Task ConfigSchemaMissing_RedRowExitsSevenAndPrintsTheDefaults()
    {
        var store = new FakeGSettings { SchemaInstalled = false };

        var (exitCode, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(store, out _));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  config schema not installed", report);
        Assert.Contains("  → install the GSettings schema: copy dev.blange.tiler.gschema.xml", report);
        Assert.Contains("ok   config log-level warn", report);
        Assert.Contains("ok   config helper-consent not given, last prompt never", report);
        Assert.Contains("ok   config enabled-positions " + string.Join(", ", ConfigDefaults.EnabledPositions), report);
    }

    [Fact]
    public async Task ConfigSchemaMissing_WarningStaysOffTheReportAndInTheCallersWriter()
    {
        var (_, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR),
            Config(new FakeGSettings { SchemaInstalled = false }, out var warning));

        Assert.Equal(GSettingsConfig.MISSING_SCHEMA_WARNING + Environment.NewLine, warning.ToString());
        Assert.DoesNotContain(GSettingsConfig.MISSING_SCHEMA_WARNING, report);
    }

    [Fact]
    public async Task UnknownSessionType_RedSessionRowExitsSevenAndSkipsTheBackend()
    {
        var (exitCode, report) = await RunAsync(sessionType: null, busAddress: null, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.StartsWith("red  session unknown", report);
        Assert.Contains("  → your desktop session did not report wayland", report);
        Assert.DoesNotContain("backend", report);
    }

    [Fact]
    public async Task UnreachableBackend_RedBackendRowNamesTheRemediationAndSkipsTheMonitors()
    {
        var backend = BackendWith(ONE_MONITOR);
        backend.Health = new HealthStatus(false, "helper bus unreachable");

        var (exitCode, report) = await RunAsync("wayland", busAddress: null, backend);

        Assert.Equal(7, exitCode);
        Assert.Contains("red  backend fake: helper bus unreachable", report);
        Assert.Contains("  → run `tiler install-helper`", report);
        Assert.DoesNotContain("monitor ", report);
    }

    [Fact]
    public async Task NoMonitorsReported_IsARedRow()
    {
        var (exitCode, report) = await RunAsync("wayland", busAddress: null, BackendWith());

        Assert.Equal(7, exitCode);
        Assert.Contains("red  monitors: none reported", report);
    }

    [Fact]
    public async Task EveryLineStartsWithAVerdictWordOrIsAnIndentedRemediation()
    {
        var backend = BackendWith();
        backend.Health = new HealthStatus(false, "helper bus unreachable");

        var (_, report) = await RunAsync("wayland", busAddress: null, backend);

        Assert.All(report.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.True(
            line.StartsWith("ok   ", StringComparison.Ordinal)
            || line.StartsWith("red  ", StringComparison.Ordinal)
            || line.StartsWith("  → ", StringComparison.Ordinal),
            $"line has no verdict: \"{line}\""));
    }

    [Fact]
    public async Task TwoRunsProduceIdenticalOutput()
    {
        var (_, first) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR));
        var (_, second) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR));

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task WaylandWithoutABus_RedHelperRowNamesTheRemediation()
    {
        var (exitCode, report) = await RunAsync("wayland", busAddress: null, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper: no session bus", report);
        Assert.Contains("  → start tiler from your desktop session", report);
    }

    [DbusFact]
    public async Task HelperNotInstalled_RedLineWithRemediation()
    {
        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper not installed", report);
        Assert.Contains("  → run `tiler install-helper`", report);
    }

    [DbusFact]
    public async Task HelperInstalledButDisabled_RedLineWithRemediation()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        manager.State = 2u;

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper installed but disabled", report);
        Assert.Contains("  → run `gnome-extensions enable tiler@blange.dev`, then log out and back in", report);
    }

    /// <summary>GNOME 51's extensions manager reports `state` as a JS number, i.e. a double variant.</summary>
    [DbusFact]
    public async Task HelperDisabledAsGNOME51Double_RedLineWithEnableRemediation()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        manager.State = 2.0;

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper installed but disabled", report);
        Assert.Contains("  → run `gnome-extensions enable tiler@blange.dev`, then log out and back in", report);
    }

    [DbusFact]
    public async Task HelperEnabledButNotActive_RedLineWithRemediation()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper enabled but not active", report);
        Assert.Contains("  → log out and back in", report);
    }

    [DbusFact]
    public async Task HelperStaleVersion_RedLineWithRemediation()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);
        helper.Version = STALE_VERSION;

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains($"red  helper {STALE_VERSION}, expected 1.0.0", report);
        Assert.Contains("  → run `tiler install-helper`", report);
    }

    /// <summary>
    /// The downgraded-app case: doctor names the direction, because the remediation is the other
    /// one (update tiler) and nothing may be re-installed over the newer helper.
    /// </summary>
    [DbusFact]
    public async Task HelperNewerVersion_RedLineSaysToUpdateTiler()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);
        helper.Version = "2.0.0";

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(7, exitCode);
        Assert.Contains("red  helper 2.0.0 is newer than tiler 1.0.0", report);
        Assert.Contains("  → update tiler; the helper was left untouched", report);
        Assert.DoesNotContain("run `tiler install-helper`", report);
    }

    [DbusFact]
    public async Task HelperRunningAtTheCompatVersion_IsGreen()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(0, exitCode);
        Assert.Contains("ok   helper 1.0.0", report);
    }

    /// <summary>
    /// The stale-version state goes through doctor's own backend wiring: the helper's own warning
    /// used to reach stderr here, where the report already prints the same fact.
    /// </summary>
    [DbusFact]
    public async Task HelperStaleVersion_KeepsStderrEmpty()
    {
        InstallHelperDirectory();
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);
        helper.Version = STALE_VERSION;
        helper.MonitorsJson = STUB_MONITORS_JSON;

        // Console.SetError is process-wide: fine while no other test class writes to stderr.
        var stderr = new StringWriter();
        var original = Console.Error;
        Console.SetError(stderr);
        int exitCode;
        string report;
        try
        {
            (exitCode, report) = await RunAsync("wayland", bus.Address, Doctor.DefaultBackends(bus.Address));
        }
        finally
        {
            Console.SetError(original);
        }

        Assert.Equal(7, exitCode);
        Assert.Contains($"red  helper {STALE_VERSION}, expected 1.0.0", report);
        Assert.Contains("ok   monitor eDP-1 1920x1080 at 0,0 work 1920x1048 at 0,32", report);
        Assert.Equal("", stderr.ToString());
    }

    /// <summary>The manager is D-Bus-activated only on newer shells; a running helper decides.</summary>
    [DbusFact]
    public async Task ManagerAbsentButHelperRunning_StaysGreen()
    {
        InstallHelperDirectory();
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var (exitCode, report) = await RunAsync("wayland", bus.Address, BackendWith(ONE_MONITOR));

        Assert.Equal(0, exitCode);
        Assert.Contains("ok   helper 1.0.0", report);
    }

    private static readonly Monitor[] ONE_MONITOR =
        [new Monitor(0, 0, 0, 1920, 1080, 0, 32, 1920, 1048, "eDP-1")];

    private static readonly Monitor[] THREE_MONITORS =
    [
        new Monitor(0, 0, 0, 1920, 1080, 0, 32, 1920, 1048, "eDP-1"),
        new Monitor(1, 1920, 0, 2560, 1440, 1920, 32, 2560, 1408, "DP-1"),
        new Monitor(2, 4480, 0, 1920, 1080, 4480, 32, 1920, 1048, "HDMI-1"),
    ];

    private const string STUB_MONITORS_JSON = """
        [{"id": 0, "x": 0, "y": 0, "width": 1920, "height": 1080, "workX": 0, "workY": 32, "workW": 1920, "workH": 1048, "name": "eDP-1"}]
        """;

    private static FakeBackend BackendWith(params Monitor[] monitors) => new() { Monitors = monitors };

    /// <summary>The `count` shortcuts a fresh profile has after `count` positions were registered.</summary>
    private static FakeKeybindingStore Keybindings(int count)
    {
        var store = new FakeKeybindingStore();
        foreach (var position in ConfigDefaults.Positions.Take(count))
        {
            var path = KeybindingManager.PathFor(position);
            store.SetCustomPaths([.. store.Paths, path]);
            store.SetEntryString(path, "binding", ConfigDefaults.Keybindings[position]);
            store.SetEntryString(path, "command", $"tiler {ConfigDefaults.Token(position)}");
        }

        return store;
    }

    private void InstallHelperDirectory() =>
        Directory.CreateDirectory(Path.Combine(_dataHome, "gnome-shell", "extensions", ShellExtensionsProbe.EXTENSION_ID));

    // A fake stands in for the backend: these tests are about the report, not the backend.
    private Task<(int ExitCode, string Report)> RunAsync(string? sessionType, string? busAddress,
        IWindowBackend backend) => RunAsync(sessionType, busAddress,
        new BackendFactory(wayland: () => backend));

    private Task<(int ExitCode, string Report)> RunAsync(string? sessionType, string? busAddress,
        IWindowBackend backend, GSettingsConfig config) => RunAsync(sessionType, busAddress,
        new BackendFactory(wayland: () => backend), config);

    private Task<(int ExitCode, string Report)> RunAsync(string? sessionType, string? busAddress,
        IWindowBackend backend, GSettingsConfig config, Func<IKeybindingStore?> keybindings) =>
        RunAsync(sessionType, busAddress, new BackendFactory(wayland: () => backend), config, keybindings);

    private Task<(int ExitCode, string Report)> RunAsync(string? sessionType, string? busAddress,
        BackendFactory backends) => RunAsync(sessionType, busAddress, backends, Config(new FakeGSettings()));

    /// <param name="keybindings">The registered shortcuts; a `null` store stands for absent media-keys schemas.</param>
    private async Task<(int ExitCode, string Report)> RunAsync(string? sessionType, string? busAddress,
        BackendFactory backends, GSettingsConfig config, Func<IKeybindingStore?>? keybindings = null,
        InstallChannelDetection? channel = null)
    {
        var output = new StringWriter();
        var exitCode = await Doctor.RunAsync(
            backends,
            sessionType,
            busAddress,
            _dataHome,
            output,
            config,
            // Nothing registered unless a test says otherwise: doctor has to report it, not fix it.
            keybindings ?? (() => Keybindings(0)),
            StubExtensionsManager.BUS_NAME,
            channel);
        return (exitCode, output.ToString());
    }

    private static GSettingsConfig Config(FakeGSettings store) => Config(store, out _);

    private static GSettingsConfig Config(FakeGSettings store, out StringWriter warning)
    {
        warning = new StringWriter();
        return new GSettingsConfig(store, warning);
    }
}
