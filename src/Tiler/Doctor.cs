using Tiler.Backends;
using Tiler.Backends.Wayland;
using Tiler.Config;
using Tiler.DBus;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler;

/// <summary>One line of the status page; `Remediation` renders indented under its row.</summary>
internal sealed record DoctorRow(bool Ok, string Text, string? Remediation = null);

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

    public static Task<int> RunAsync()
    {
        var busAddress = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        return RunAsync(
            DefaultBackends(busAddress),
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            busAddress,
            DataHome(),
            Console.Out,
            // Doctor reports a missing schema as its own red row; its stderr stays empty (cli.md).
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
        var rows = new List<DoctorRow>();
        var kind = SessionDetector.Resolve(sessionType);
        rows.Add(kind switch
        {
            BackendKind.Wayland => new DoctorRow(true, "session wayland"),
            BackendKind.X11 => new DoctorRow(false, "session x11 unsupported",
                "tiler supports Wayland sessions only; run it from a Wayland session"),
            // Not exit 6: an unknown session is one red row here, not the end of the report.
            _ => new DoctorRow(false, "session unknown",
                "your desktop session did not report wayland; set XDG_SESSION_TYPE to wayland"),
        });

        if (kind is BackendKind.Wayland)
        {
            var backend = backends.Create(sessionType);
            var health = await backend.CheckAsync().ConfigureAwait(false);
            rows.Add(health.Ok
                ? new DoctorRow(true, $"backend {backend.Name} ({health.Detail})")
                : new DoctorRow(false, $"backend {backend.Name}: {health.Detail}",
                    WaylandBackend.REMEDIATION));

            if (health.Ok)
            {
                var monitors = await backend.GetMonitorsAsync().ConfigureAwait(false);
                rows.AddRange(monitors.Count == 0
                    ? [new DoctorRow(false, "monitors: none reported")]
                    : monitors.Select(monitor => new DoctorRow(true, MonitorText(monitor))));
            }

            rows.Add(HelperRow(await ShellExtensionsProbe.ProbeAsync(busAddress, dataHome, shellBusName)
                .ConfigureAwait(false)));
        }

        rows.AddRange(ConfigRows(config));
        rows.AddRange(KeybindingsRows(openKeybindings));
        rows.Add(InstallChannelRow(channel ?? new InstallChannelDetection(InstallChannel.System)));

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
    /// </summary>
    private static DoctorRow InstallChannelRow(InstallChannelDetection detection)
    {
        var text = $"installed via: {detection.Channel.ToString().ToLowerInvariant()}";
        return new DoctorRow(true,
            detection.Warning is { } warning ? $"{text} ({warning})" : text);
    }

    private static DoctorRow HelperRow(HelperReport report) => report.State switch
    {
        HelperState.NoSessionBus => new(false, "helper: no session bus",
            "start tiler from your desktop session; $DBUS_SESSION_BUS_ADDRESS is unset"),
        HelperState.NotInstalled => new(false, "helper not installed", INSTALL_HELPER),
        HelperState.Disabled => new(false, "helper installed but disabled", ENABLE_HELPER),
        HelperState.NotActive => new(false, "helper enabled but not active",
            "log out and back in so the shell loads the extension"),
        HelperState.Running when report.Version == WaylandBackend.HELPER_COMPAT_VERSION =>
            new(true, $"helper {report.Version}"),
        // Both directions matter: an older helper is re-installed, a newer one means this tiler is
        // the stale half and must not touch it.
        HelperState.Running when report.Version is { } version
            && HelperUpgrade.Compare(version, WaylandBackend.HELPER_COMPAT_VERSION) is VersionDirection.Newer =>
            new(false, $"helper {version} is newer than tiler {WaylandBackend.HELPER_COMPAT_VERSION}", UPDATE_TILER),
        HelperState.Running => new(false,
            $"helper {report.Version}, expected {WaylandBackend.HELPER_COMPAT_VERSION}", INSTALL_HELPER),
        _ => new(false, "helper installed; extension state unknown", INSTALL_HELPER),
    };

    /// <summary>
    /// One row per position, all green: a session without the media-keys schemas cannot register any
    /// shortcut at all, so that is the one red case (the same fact `--install-keybindings` exits 7
    /// for). Everything else is information — conflicts included — and nothing registered is still
    /// just `missing`, so the install remediation rides on the first row.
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
            return [new DoctorRow(false, "keybindings: GNOME shortcut schemas missing", INSTALL_KEYBINDING_SCHEMAS)];
        }

        var paths = store.GetCustomPaths();
        var texts = new List<string>();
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
                    texts.Add($"keybinding {token}: registered {binding} — {command}");
                }
                else
                {
                    // keybindings.md ## Lifecycle: an empty binding is the per-position disable.
                    texts.Add($"keybinding {token}: disabled '' — {command}");
                }

                continue;
            }

            var fallback = ConfigDefaults.Keybindings[position];
            texts.Add(KeybindingManager.Conflict(store, fallback) is { } owner
                ? $"keybinding {token}: conflicting {fallback} in use by {owner}"
                : $"keybinding {token}: missing");
        }

        return texts.Select((text, index) => new DoctorRow(true, text,
            index == 0 && registered == 0 ? INSTALL_KEYBINDINGS : null));
    }

    /// <summary>
    /// cli.md reserves the schema row and asks for the effective values; both keep the verdict-first
    /// line format. The list is printed in enum order so two runs diff clean.
    /// </summary>
    private static IEnumerable<DoctorRow> ConfigRows(GSettingsConfig config) =>
    [
        config.SchemaInstalled
            ? new DoctorRow(true, $"config schema {ConfigDefaults.SchemaId}")
            : new DoctorRow(false, "config schema not installed", INSTALL_SCHEMA),
        new DoctorRow(true, "config enabled-positions " + string.Join(", ",
            ConfigDefaults.Positions.Where(config.EnabledPositions.Contains).Select(ConfigDefaults.Token))),
        new DoctorRow(true, $"config log-level {config.LogLevel}"),
        new DoctorRow(true, "config helper-consent "
            + (config.HelperConsentGiven ? "given" : "not given") + ", last prompt "
            + (config.HelperPromptLastDate is { Length: > 0 } date ? date : "never")),
    ];

    private static string MonitorText(Monitor monitor) =>
        $"monitor {monitor.Name} {monitor.Width}x{monitor.Height} at {monitor.X},{monitor.Y} " +
        $"work {monitor.WorkWidth}x{monitor.WorkHeight} at {monitor.WorkX},{monitor.WorkY}";

    internal static string DataHome() =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dataHome
            ? dataHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
}
