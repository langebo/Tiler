using Tiler.Backends;
using Tiler.Config;
using Tiler.DBus;
using Tiler.Gui;
using Tiler.Tests.Config;
using Xunit;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.Tests;

/// <summary>
/// The Status section's rendering table (docs/features/settings-dialog.md § Status): fixture
/// `doctor` rows in, dot verdict + detail + tooltip out, one case per subsystem state. The last test
/// goes through doctor's own gather on the wire, so the folding reads the strings doctor really writes.
/// </summary>
[Collection(HelperBusCollection.Name)]
public sealed class DialogStatusTests(HelperBusFixture bus) : IDisposable
{
    private const string X11_REMEDIATION =
        "tiler supports Wayland sessions only; run it from a Wayland session";
    private const string INSTALL_HELPER =
        "run `tiler install-helper`; after install a shell restart may be required";
    private const string INSTALL_SCHEMA =
        "install the GSettings schema: copy dev.blange.tiler.gschema.xml to /usr/share/glib-2.0/schemas, then run `glib-compile-schemas /usr/share/glib-2.0/schemas`";
    private const string INSTALL_KEYBINDINGS = "run `tiler doctor --install-keybindings`";
    private const string ENABLE_HELPER = "run `gnome-extensions enable tiler@blange.dev`, then log out and back in";

    /// <summary>One healthy Wayland report: one row per line doctor prints.</summary>
    private static readonly DoctorRow[] HEALTHY =
    [
        new(Subsystem.Session, DoctorSeverity.Green, "session wayland"),
        new(Subsystem.Backend, DoctorSeverity.Green, "backend wayland (helper 1.0.0)"),
        new(Subsystem.Backend, DoctorSeverity.Green,
            "monitor eDP-1 1920x1080 at 0,0 work 1920x1048 at 0,32"),
        new(Subsystem.Helper, DoctorSeverity.Green, "helper 1.0.0"),
        new(Subsystem.Config, DoctorSeverity.Green, "config schema dev.blange.tiler"),
        new(Subsystem.Config, DoctorSeverity.Green, "config enabled-positions full, left-half"),
        new(Subsystem.Config, DoctorSeverity.Green, "config log-level warn"),
        new(Subsystem.Config, DoctorSeverity.Green, "config helper-consent given, last prompt never"),
        new(Subsystem.Config, DoctorSeverity.Green, "keybinding full: registered <Super><Ctrl>Return — tiler full"),
        new(Subsystem.Config, DoctorSeverity.Green, "keybinding left-half: missing"),
        new(Subsystem.Config, DoctorSeverity.Green, "installed via: system"),
    ];

    private static readonly DoctorRow[] CONFIG_ROWS = [.. HEALTHY.Where(row => row.Subsystem == Subsystem.Config)];

    private static readonly Monitor[] ONE_MONITOR =
        [new Monitor(0, 0, 0, 1920, 1080, 0, 32, 1920, 1048, "eDP-1")];

    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-status-").FullName;

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    [Fact]
    public void SessionOk_IsGreenAndNamesTheSession() =>
        AssertStatus(Subsystem.Session,
            [new(Subsystem.Session, DoctorSeverity.Green, "session wayland")],
            DoctorSeverity.Green, "session wayland", null);

    [Fact]
    public void SessionX11_IsRedWithTheWaylandOnlyRemediation() =>
        AssertStatus(Subsystem.Session,
            [new(Subsystem.Session, DoctorSeverity.Red, "session x11 unsupported", X11_REMEDIATION)],
            DoctorSeverity.Red, "session x11 unsupported", X11_REMEDIATION);

    [Fact]
    public void BackendOk_SumsUpTheMonitorCount() =>
        AssertStatus(Subsystem.Backend,
            [
                new(Subsystem.Backend, DoctorSeverity.Green, "backend wayland (helper 1.0.0)"),
                new(Subsystem.Backend, DoctorSeverity.Green,
                    "monitor eDP-1 1920x1080 at 0,0 work 1920x1048 at 0,32"),
            ],
            DoctorSeverity.Green, "backend wayland (helper 1.0.0), 1 monitor", null);

    [Fact]
    public void BackendTwoMonitors_CountsBoth() =>
        AssertStatus(Subsystem.Backend,
            [
                new(Subsystem.Backend, DoctorSeverity.Green, "backend wayland (helper 1.0.0)"),
                new(Subsystem.Backend, DoctorSeverity.Green,
                    "monitor eDP-1 1920x1080 at 0,0 work 1920x1048 at 0,32"),
                new(Subsystem.Backend, DoctorSeverity.Green,
                    "monitor DP-1 2560x1440 at 1920,0 work 2560x1408 at 1920,32"),
            ],
            DoctorSeverity.Green, "backend wayland (helper 1.0.0), 2 monitors", null);

    [Fact]
    public void BackendBroken_IsRedWithTheHelperRemediation() =>
        AssertStatus(Subsystem.Backend,
            [
                new(Subsystem.Backend, DoctorSeverity.Red, "backend wayland: helper not installed",
                    INSTALL_HELPER),
            ],
            DoctorSeverity.Red, "backend wayland: helper not installed", INSTALL_HELPER);

    [Fact]
    public void HelperOk_IsGreenWithTheVersion() =>
        AssertStatus(Subsystem.Helper,
            [new(Subsystem.Helper, DoctorSeverity.Green, "helper 1.0.0")],
            DoctorSeverity.Green, "helper 1.0.0", null);

    [Fact]
    public void HelperDisabled_IsRedWithTheEnableRemediation() =>
        AssertStatus(Subsystem.Helper,
            [new(Subsystem.Helper, DoctorSeverity.Red, "helper installed but disabled", ENABLE_HELPER)],
            DoctorSeverity.Red, "helper installed but disabled", ENABLE_HELPER);

    /// <summary>The one green row that is a summary rather than a line of doctor's report.</summary>
    [Fact]
    public void ConfigOk_FoldsTheInstallChannelAndTheShortcutCount() =>
        AssertStatus(Subsystem.Config, CONFIG_ROWS,
            DoctorSeverity.Green, "installed via: system, 1/2 shortcuts registered", null);

    [Fact]
    public void ConfigConsentNotGiven_IsAmberWithoutATooltip() =>
        AssertStatus(Subsystem.Config,
            [
                .. CONFIG_ROWS.Where(row => !row.Text.StartsWith("config helper-consent", StringComparison.Ordinal)),
                new(Subsystem.Config, DoctorSeverity.Amber, "config helper-consent not given, last prompt never"),
            ],
            DoctorSeverity.Amber, "config helper-consent not given, last prompt never", null);

    /// <summary>Where doctor finds no shortcut registered, the first keybinding row carries the hint.</summary>
    [Fact]
    public void ConfigNothingRegistered_IsAmberWithTheInstallRemediation() =>
        AssertStatus(Subsystem.Config,
            [
                .. CONFIG_ROWS.Where(row => !row.Text.StartsWith(Doctor.KEYBINDING_ROW, StringComparison.Ordinal)),
                new(Subsystem.Config, DoctorSeverity.Amber, "keybinding full: missing", INSTALL_KEYBINDINGS),
                new(Subsystem.Config, DoctorSeverity.Green, "keybinding left-half: missing"),
            ],
            DoctorSeverity.Amber, "keybinding full: missing", INSTALL_KEYBINDINGS);

    [Fact]
    public void ConfigSchemaMissing_IsRedWithTheInstallRemediation() =>
        AssertStatus(Subsystem.Config,
            [new(Subsystem.Config, DoctorSeverity.Red, "config schema not installed", INSTALL_SCHEMA)],
            DoctorSeverity.Red, "config schema not installed", INSTALL_SCHEMA);

    /// <summary>The worst row of a subsystem speaks for it, wherever it sits in doctor's order.</summary>
    [Fact]
    public void MixedSeverities_TheWorstRowWinsWithItsOwnTooltip()
    {
        var rows = ComposeWith(Subsystem.Config,
        [
            new(Subsystem.Config, DoctorSeverity.Amber, "config helper-consent not given, last prompt never"),
            new(Subsystem.Config, DoctorSeverity.Red, "config schema not installed", INSTALL_SCHEMA),
            new(Subsystem.Config, DoctorSeverity.Green, "installed via: system"),
        ]);

        var config = rows.Single(statusRow => statusRow.Label == nameof(Subsystem.Config));
        Assert.Equal(DoctorSeverity.Red, config.Severity);
        Assert.Equal("config schema not installed", config.Detail);
        Assert.Equal(INSTALL_SCHEMA, config.Tooltip);
    }

    /// <summary>A non-Wayland session reports no helper rows at all; the helper is not the problem there.</summary>
    [Fact]
    public void NoHelperRows_ReadsAsNotApplicable()
    {
        var helper = StatusModel.Compose(CONFIG_ROWS).Single(row => row.Label == nameof(Subsystem.Helper));

        Assert.Equal(DoctorSeverity.Green, helper.Severity);
        Assert.Equal("not applicable (non-Wayland session)", helper.Detail);
        Assert.Null(helper.Tooltip);
    }

    [Fact]
    public void Compose_FourRowsInTheSpecsOrder() =>
        Assert.Equal(["Session", "Backend", "Helper", "Config"],
            StatusModel.Compose(HEALTHY).Select(row => row.Label));

    /// <summary>Until the first gather lands the dots are amber and say nothing yet.</summary>
    [Fact]
    public void Placeholder_FourAmberRowsWaitingForTheFirstGather()
    {
        Assert.Equal(["Session", "Backend", "Helper", "Config"],
            StatusModel.Placeholder.Select(row => row.Label));
        Assert.All(StatusModel.Placeholder, row =>
        {
            Assert.Equal(DoctorSeverity.Amber, row.Severity);
            Assert.Equal("…", row.Detail);
        });
    }

    /// <summary>
    /// The config fold without a bus, against doctor's own config/keybinding/channel rows: the one
    /// place the Status model reads doctor's text, so a reworded row would fail here, not on screen.
    /// </summary>
    [Fact]
    public async Task Compose_FoldsDoctorsOwnConfigRowsIntoTheSummaryLine()
    {
        var settings = new FakeGSettings();
        settings.SetBoolean(ConfigDefaults.HelperConsentKey, true);

        var doctorRows = await Doctor.GatherAsync(
            new BackendFactory(wayland: () => new FakeBackend()),
            "x11",
            busAddress: null,
            _dataHome,
            TextWriter.Null,
            new GSettingsConfig(settings, TextWriter.Null),
            () => Keybindings(3));

        var config = StatusModel.Compose(doctorRows).Single(row => row.Label == nameof(Subsystem.Config));

        Assert.Equal(DoctorSeverity.Green, config.Severity);
        Assert.Equal($"installed via: system, 3/{ConfigDefaults.Positions.Count} shortcuts registered",
            config.Detail);
    }

    /// <summary>
    /// The open-window refresh, one tick in: the helper is disabled on the wire, doctor's gather sees
    /// it, and the Status model turns that row red with the same hint the CLI prints.
    /// </summary>
    [DbusFact]
    public async Task DisabledHelper_GatheredRowsTurnTheHelperDotRedWithTheEnableTooltip()
    {
        Directory.CreateDirectory(Path.Combine(_dataHome, "gnome-shell", "extensions",
            ShellExtensionsProbe.EXTENSION_ID));
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        manager.State = 2u;

        var doctorRows = await Doctor.GatherAsync(
            new BackendFactory(wayland: () => new FakeBackend { Monitors = ONE_MONITOR }),
            "wayland",
            bus.Address,
            _dataHome,
            TextWriter.Null,
            new GSettingsConfig(new FakeGSettings(), TextWriter.Null),
            () => Keybindings(3),
            StubExtensionsManager.BUS_NAME);

        var helper = StatusModel.Compose(doctorRows).Single(row => row.Label == nameof(Subsystem.Helper));

        Assert.Equal(DoctorSeverity.Red, helper.Severity);
        Assert.Equal("helper installed but disabled", helper.Detail);
        Assert.Equal(ENABLE_HELPER, helper.Tooltip);
    }

    private static void AssertStatus(Subsystem subsystem, DoctorRow[] subsystemRows,
        DoctorSeverity severity, string detail, string? tooltip)
    {
        var row = ComposeWith(subsystem, subsystemRows).Single(statusRow => statusRow.Label == subsystem.ToString());

        Assert.Equal(severity, row.Severity);
        Assert.Equal(detail, row.Detail);
        Assert.Equal(tooltip, row.Tooltip);
    }

    private static IReadOnlyList<StatusRow> ComposeWith(Subsystem subsystem, DoctorRow[] rows) =>
        StatusModel.Compose([.. HEALTHY.Where(row => row.Subsystem != subsystem), .. rows]);

    /// <summary>The `count` shortcuts a fresh profile has after `count` positions were registered.</summary>
    private static FakeKeybindingStore Keybindings(int count)
    {
        var store = new FakeKeybindingStore();
        foreach (var position in ConfigDefaults.Positions.Take(count))
        {
            var path = KeybindingManager.PathFor(position);
            store.SetCustomPaths([.. store.Paths, path]);
            store.SetEntryString(path, KeybindingManager.BINDING_KEY, ConfigDefaults.Keybindings[position]);
            store.SetEntryString(path, KeybindingManager.COMMAND_KEY, $"tiler {ConfigDefaults.Token(position)}");
        }

        return store;
    }
}
