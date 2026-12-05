using Tiler.Backends;
using Tiler.Backends.Wayland;
using Tiler.Config;
using Tiler.DBus;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler;

/// <summary>Where a <see cref="DoctorRow"/> belongs on the Status section's four lines.</summary>
internal enum Subsystem
{
    Session,
    Backend,
    Helper,
    Config,
}

/// <summary>
/// `doctor`'s own verdict per row. <see cref="Green"/> is fine, <see cref="Red"/> is broken; the
/// CLI has no third word, so <see cref="Amber"/> still prints `ok` and exists for the dialog only.
/// </summary>
internal enum DoctorSeverity
{
    Green,
    Amber,
    Red,
}

/// <summary>One line of the status page; `Remediation` renders indented under its row.</summary>
internal sealed record DoctorRow(Subsystem Subsystem, DoctorSeverity Severity, string Text,
    string? Remediation = null)
{
    /// <summary>The CLI's single verdict bit: only red fails the report.</summary>
    public bool Ok => Severity is not DoctorSeverity.Red;
}

/// <summary>
/// `tiler doctor` from docs/features/cli.md: one verdict-first line per subsystem, fixed strings
/// only (no timestamps, no ANSI) so two runs on the same machine diff clean, and exit 7 when any
/// row is red. Backend health and the monitor list come from the seams a tile uses, so the report
/// cannot disagree with what a keybinding would do.
/// </summary>
internal static class Doctor
{
    private const string INSTALL_HELPER = "run `tiler install-helper`; after install a shell restart may be required";
    private const string UPDATE_TILER = "update tiler; the helper was left untouched";
    private const string ENABLE_HELPER = "run `gnome-extensions enable tiler@blange.dev`, then log out and back in";
    private const string INSTALL_SCHEMA =
        "install the GSettings schema: copy dev.blange.tiler.gschema.xml to /usr/share/glib-2.0/schemas, then run `glib-compile-schemas /usr/share/glib-2.0/schemas`";
    private const string INSTALL_KEYBINDINGS = "run `tiler doctor --install-keybindings`";
    private const string INSTALL_KEYBINDING_SCHEMAS =
        "install the GNOME shortcut schemas (org.gnome.settings-daemon.plugins.media-keys), then run `tiler doctor --install-keybindings`";

    // Line openers the Status section folds on (`Gui/StatusModel`), so producer and reader share one
    // spelling: these rows carry no other mark of what they are.
    internal const string MONITOR_ROW = "monitor ";
    internal const string KEYBINDING_ROW = "keybinding ";
    internal const string CHANNEL_ROW = "installed via: ";

    public static async Task<int> RunAsync()
    {
        var rows = await GatherAsync().ConfigureAwait(false);
        return Print(rows, Console.Out);
    }

    /// <summary>
    /// The production wiring: the same rows, from the same env reads, that `tiler doctor` prints, so the
    /// dialog's Status section cannot disagree with the CLI.
    /// </summary>
    internal static Task<IReadOnlyList<DoctorRow>> GatherAsync()
    {
        var busAddress = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        return GatherAsync(
            DefaultBackends(busAddress),
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            busAddress,
            DataHome(),
            // Doctor reports a missing schema as its own red row; its stderr stays empty (cli.md).
            TextWriter.Null,
            new GSettingsConfig(TextWriter.Null),
            GirCoreKeybindingStore.Open,
            channel: InstallChannels.Detect());
    }

    /// <summary>
    /// The production wiring, shared with the tests so they pin doctor's own backend rather than a
    /// stand-in.
    /// </summary>
    internal static BackendFactory DefaultBackends(string? busAddress) => new(
        wayland: () => new WaylandBackend(busAddress));

    /// <param name="shellBusName">See <see cref="ShellExtensionsProbe.ProbeAsync"/>: a wire-test seam.</param>
    /// <param name="openKeybindings">The shortcut store; `null` means the media-keys schemas are absent.</param>
    /// <param name="channel">The install channel to report; `null` means a system install.</param>
    internal static async Task<int> RunAsync(BackendFactory backends, string? sessionType,
        string? busAddress, string dataHome, TextWriter output, GSettingsConfig config,
        Func<IKeybindingStore?> openKeybindings, string shellBusName = ShellExtensionsProbe.SHELL_BUS_NAME,
        InstallChannelDetection? channel = null)
    {
        var rows = await GatherAsync(backends, sessionType, busAddress, dataHome, output, config,
            openKeybindings, shellBusName, channel).ConfigureAwait(false);
        return Print(rows, output);
    }

    /// <param name="output">Unused by the gather; the `RunAsync` overload prints the rows it returns.</param>
    internal static async Task<IReadOnlyList<DoctorRow>> GatherAsync(BackendFactory backends, string? sessionType,
        string? busAddress, string dataHome, TextWriter output, GSettingsConfig config,
        Func<IKeybindingStore?> openKeybindings, string shellBusName = ShellExtensionsProbe.SHELL_BUS_NAME,
        InstallChannelDetection? channel = null)
    {
        var rows = new List<DoctorRow>();
        var kind = SessionDetector.Resolve(sessionType);
        rows.Add(kind switch
        {
            BackendKind.Wayland => new DoctorRow(Subsystem.Session, DoctorSeverity.Green, "session wayland"),
            BackendKind.X11 => new DoctorRow(Subsystem.Session, DoctorSeverity.Red, "session x11 unsupported",
                "tiler supports Wayland sessions only; run it from a Wayland session"),
            // Not exit 6: an unknown session is one red row here, not the end of the report.
            _ => new DoctorRow(Subsystem.Session, DoctorSeverity.Red, "session unknown",
                "your desktop session did not report wayland; set XDG_SESSION_TYPE to wayland"),
        });

        if (kind is BackendKind.Wayland)
        {
            var backend = backends.Create(sessionType);
            var health = await backend.CheckAsync().ConfigureAwait(false);
            rows.Add(health.Ok
                ? new DoctorRow(Subsystem.Backend, DoctorSeverity.Green,
                    $"backend {backend.Name} ({health.Detail})")
                : new DoctorRow(Subsystem.Backend, DoctorSeverity.Red,
                    $"backend {backend.Name}: {health.Detail}", WaylandBackend.REMEDIATION));

            if (health.Ok)
            {
                var monitors = await backend.GetMonitorsAsync().ConfigureAwait(false);
                rows.AddRange(monitors.Count == 0
                    ? [new DoctorRow(Subsystem.Backend, DoctorSeverity.Red, "monitors: none reported")]
                    : monitors.Select(monitor =>
                        new DoctorRow(Subsystem.Backend, DoctorSeverity.Green, MonitorText(monitor))));
            }

            rows.Add(HelperRow(await ShellExtensionsProbe.ProbeAsync(busAddress, dataHome, shellBusName)
                .ConfigureAwait(false)));
        }

        rows.AddRange(ConfigRows(config));
        rows.AddRange(KeybindingsRows(openKeybindings));
        rows.Add(InstallChannelRow(channel ?? new InstallChannelDetection(InstallChannel.System)));

        return rows;
    }

    /// <summary>
    /// The same bytes <see cref="Print"/> writes, for the About frame's clipboard copy: one renderer
    /// means the pasted report and the terminal report cannot drift.
    /// </summary>
    internal static string RenderReport(IReadOnlyList<DoctorRow> rows)
    {
        var output = new StringWriter();
        Print(rows, output);
        return output.ToString();
    }

    private static int Print(IReadOnlyList<DoctorRow> rows, TextWriter output)
    {
        foreach (var row in rows)
        {
            output.WriteLine($"{(row.Ok ? "ok" : "red"),-5}{row.Text}");
            if (row.Remediation is { } remediation)
            {
                output.WriteLine($"  → {remediation}");
            }
        }

        // 7 is cli.md's "doctor found broken state"; TilerErrors inlines its exit codes the same way.
        return rows.All(row => row.Ok) ? 0 : 7;
    }

    /// <summary>
    /// Green even when the flatpak id is not ours: a tiler started by another app's bundle still
    /// tiles, and the row names the mismatch so the report explains the system command it writes.
    /// Amber for the dialog, where the mismatch is the one thing worth looking at.
    /// </summary>
    private static DoctorRow InstallChannelRow(InstallChannelDetection detection)
    {
        var text = $"{CHANNEL_ROW}{detection.Channel.ToString().ToLowerInvariant()}";
        return detection.Warning is { } warning
            ? new DoctorRow(Subsystem.Config, DoctorSeverity.Amber, $"{text} ({warning})")
            : new DoctorRow(Subsystem.Config, DoctorSeverity.Green, text);
    }

    private static DoctorRow HelperRow(HelperReport report) => report.State switch
    {
        HelperState.NoSessionBus => new(Subsystem.Helper, DoctorSeverity.Red, "helper: no session bus",
            "start tiler from your desktop session; $DBUS_SESSION_BUS_ADDRESS is unset"),
        HelperState.NotInstalled => new(Subsystem.Helper, DoctorSeverity.Red, "helper not installed",
            INSTALL_HELPER),
        HelperState.Disabled => new(Subsystem.Helper, DoctorSeverity.Red, "helper installed but disabled",
            ENABLE_HELPER),
        HelperState.NotActive => new(Subsystem.Helper, DoctorSeverity.Red, "helper enabled but not active",
            "log out and back in so the shell loads the extension"),
        HelperState.Running when report.Version == WaylandBackend.HELPER_COMPAT_VERSION =>
            new(Subsystem.Helper, DoctorSeverity.Green, $"helper {report.Version}"),
        // Both directions matter: an older helper is re-installed, a newer one means this tiler is
        // the stale half and must not touch it.
        HelperState.Running when report.Version is { } version
            && HelperUpgrade.Compare(version, WaylandBackend.HELPER_COMPAT_VERSION) is VersionDirection.Newer =>
            new(Subsystem.Helper, DoctorSeverity.Red,
                $"helper {version} is newer than tiler {WaylandBackend.HELPER_COMPAT_VERSION}", UPDATE_TILER),
        HelperState.Running => new(Subsystem.Helper, DoctorSeverity.Red,
            $"helper {report.Version}, expected {WaylandBackend.HELPER_COMPAT_VERSION}", INSTALL_HELPER),
        _ => new(Subsystem.Helper, DoctorSeverity.Red, "helper installed; extension state unknown",
            INSTALL_HELPER),
    };

    /// <summary>
    /// One row per position: a session without the media-keys schemas cannot register any shortcut at
    /// all, so that is the one red case (the same fact `--install-keybindings` exits 7 for).
    /// Everything else is information — conflicts included — so the CLI still prints `ok`; the two
    /// actionable cases (a conflict, nothing registered) are amber for the dialog.
    /// </summary>
    private static IEnumerable<DoctorRow> KeybindingsRows(Func<IKeybindingStore?> open)
    {
        IKeybindingStore? store;
        try
        {
            store = open();
        }
        catch (Exception)
        {
            store = null;
        }

        if (store is not { SchemaInstalled: true })
        {
            return
            [
                new DoctorRow(Subsystem.Config, DoctorSeverity.Red,
                    "keybindings: GNOME shortcut schemas missing", INSTALL_KEYBINDING_SCHEMAS),
            ];
        }

        var paths = store.GetCustomPaths();
        var rows = new List<DoctorRow>();
        var registered = 0;
        foreach (var position in ConfigDefaults.Positions)
        {
            var path = KeybindingManager.PathFor(position);
            var token = ConfigDefaults.Token(position);
            if (paths.Contains(path))
            {
                var binding = store.GetEntryString(path, KeybindingManager.BINDING_KEY);
                var command = store.GetEntryString(path, KeybindingManager.COMMAND_KEY);
                if (binding.Length > 0)
                {
                    registered++;
                    rows.Add(new DoctorRow(Subsystem.Config, DoctorSeverity.Green,
                        $"{KEYBINDING_ROW}{token}: registered {binding} — {command}"));
                }
                else
                {
                    // keybindings.md ## Lifecycle: an empty binding is the per-position disable.
                    rows.Add(new DoctorRow(Subsystem.Config, DoctorSeverity.Green,
                        $"{KEYBINDING_ROW}{token}: disabled '' — {command}"));
                }

                continue;
            }

            var fallback = ConfigDefaults.Keybindings[position];
            rows.Add(KeybindingManager.Conflict(store, fallback) is { } owner
                ? new DoctorRow(Subsystem.Config, DoctorSeverity.Amber,
                    $"{KEYBINDING_ROW}{token}: conflicting {fallback} in use by {owner}")
                : new DoctorRow(Subsystem.Config, DoctorSeverity.Green, $"{KEYBINDING_ROW}{token}: missing"));
        }

        // Nothing registered is still just `missing` in the CLI, so the install hint rides on the
        // first row; the dialog shows that row amber with the same hint as its tooltip.
        if (registered == 0)
        {
            rows[0] = rows[0] with { Severity = DoctorSeverity.Amber, Remediation = INSTALL_KEYBINDINGS };
        }

        return rows;
    }

    /// <summary>
    /// cli.md reserves the schema row and asks for the effective values; both keep the verdict-first
    /// line format. The list is printed in enum order so two runs diff clean.
    /// </summary>
    private static IEnumerable<DoctorRow> ConfigRows(GSettingsConfig config) =>
    [
        config.SchemaInstalled
            ? new DoctorRow(Subsystem.Config, DoctorSeverity.Green, $"config schema {ConfigDefaults.SchemaId}")
            : new DoctorRow(Subsystem.Config, DoctorSeverity.Red, "config schema not installed", INSTALL_SCHEMA),
        new DoctorRow(Subsystem.Config, DoctorSeverity.Green, "config enabled-positions " + string.Join(", ",
            ConfigDefaults.Positions.Where(config.EnabledPositions.Contains).Select(ConfigDefaults.Token))),
        new DoctorRow(Subsystem.Config, DoctorSeverity.Green, $"config log-level {config.LogLevel}"),
        // Consent not given is the first-run state, not a fault: green for the CLI, amber for the
        // dialog, and nothing to remediate from here.
        new DoctorRow(Subsystem.Config,
            config.HelperConsentGiven ? DoctorSeverity.Green : DoctorSeverity.Amber,
            "config helper-consent " + (config.HelperConsentGiven ? "given" : "not given") + ", last prompt "
            + (config.HelperPromptLastDate is { Length: > 0 } date ? date : "never")),
    ];

    private static string MonitorText(Monitor monitor) =>
        $"{MONITOR_ROW}{monitor.Name} {monitor.Width}x{monitor.Height} at {monitor.X},{monitor.Y} " +
        $"work {monitor.WorkWidth}x{monitor.WorkHeight} at {monitor.WorkX},{monitor.WorkY}";

    internal static string DataHome() =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dataHome
            ? dataHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
}
