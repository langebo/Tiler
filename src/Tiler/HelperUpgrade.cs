using System.Globalization;
using Tiler.Backends;
using Tiler.Backends.Wayland;
using Tiler.Config;
using Tiler.DBus;

namespace Tiler;

/// <summary>Which way the running helper differs from the embedded one.</summary>
internal enum VersionDirection
{
    Older,
    Equal,
    Newer,
}

/// <summary>
/// The tile path's view of the environment: the session, the stores a re-install touches, and the
/// writer for the one sentence a user who did not ask for an update may still need.
/// </summary>
internal sealed record UpgradeSeams
{
    public required string? SessionType { get; init; }

    public required string DataHome { get; init; }

    /// <summary>
    /// Both stores are built on first use: a non-Wayland session, the common early return, opens
    /// neither GSettings nor GLib.
    /// </summary>
    public required Lazy<GSettingsConfig> Config { get; init; }

    public required Lazy<IGSettings> Shell { get; init; }

    public string? BusAddress { get; init; }

    public TextWriter Diagnostics { get; init; } = Console.Error;

    public bool Verbose { get; init; }

    /// <summary>False when stdin is not a terminal: a keybinding press has nobody to answer a question.</summary>
    public bool Interactive { get; init; }

    public TextReader Input { get; init; } = TextReader.Null;

    /// <summary>
    /// The consent question and its answer, on stderr: stdout stays reserved for a command's own
    /// report (cli.md), and a tile invocation prints none.
    /// </summary>
    public TextWriter PromptOutput { get; init; } = Console.Error;

    /// <summary>
    /// A seam because the shipped 1.0.0 has no older minor: the minor/patch branch is only
    /// reachable with a version pair above it.
    /// </summary>
    public string EmbeddedVersion { get; init; } = WaylandBackend.HELPER_COMPAT_VERSION;
}

/// <summary>
/// The tile path's half of docs/features/wayland-helper.md: the once-a-day consent question while
/// the helper is missing (steps 2-7), then on a keybinding press the upgrade (steps 4-5) — a helper
/// older than the embedded one is re-extracted without a question once consent exists, a helper
/// newer than this tiler is reported and left alone. The writing stays <see cref="HelperInstall"/>'s
/// — this type only decides whether the write happens and what the user is told.
/// </summary>
internal static class HelperUpgrade
{
    /// <summary>Production wiring: the session's environment and the one CLI flag.</summary>
    public static Task RunAsync(bool verbose) => RunAsync(new UpgradeSeams
    {
        SessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
        DataHome = Doctor.DataHome(),
        Config = new(() => new GSettingsConfig(Console.Error)),
        Shell = new(() => GirCoreGSettings.Open(HelperInstall.SHELL_SCHEMA_ID)),
        BusAddress = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"),
        Verbose = verbose,
        Interactive = !Console.IsInputRedirected,
        Input = Console.In,
    });

    internal static async Task RunAsync(UpgradeSeams seams)
    {
        if (SessionDetector.Resolve(seams.SessionType) != BackendKind.Wayland)
        {
            return;
        }

        // The probe is the one place that knows whether the helper exists: a missing one gets the
        // once-a-day consent question, every other state is `install-helper`'s or doctor's to report.
        var report = await ShellExtensionsProbe.ProbeAsync(seams.BusAddress, seams.DataHome)
            .ConfigureAwait(false);
        if (report.State is HelperState.NotInstalled)
        {
            await OfferInstallAsync(seams).ConfigureAwait(false);
        }

        if (report is not { State: HelperState.Running, Version: { } running })
        {
            return;
        }

        switch (Compare(running, seams.EmbeddedVersion))
        {
            case null:
                // A version this build cannot order is never replaced on a guess.
                seams.Diagnostics.WriteLine(
                    $"tiler: warning: helper version {running} is not a dotted version, expected {seams.EmbeddedVersion}; continuing");
                return;
            case VersionDirection.Equal:
                return;
            case VersionDirection.Newer:
                // A downgraded tiler must not replace a helper whose API may be ahead of it.
                seams.Diagnostics.WriteLine(
                    $"tiler: warning: helper version {running} is newer than this tiler ({seams.EmbeddedVersion}); update tiler, helper untouched");
                return;
        }

        // Older. Without consent this is the same warning the tile path has always printed (Q3):
        // nobody agreed to files being written, so nothing is written.
        if (!seams.Config.Value.HelperConsentGiven)
        {
            seams.Diagnostics.WriteLine(StaleWarning(running, seams.EmbeddedVersion));
            return;
        }

        await UpgradeAsync(seams, running).ConfigureAwait(false);
    }

    /// <summary>
    /// The first-run consent question (wayland-helper.md steps 2-7) on a tile invocation: at most one
    /// prompt a day, only where somebody can answer it, and only while nobody has agreed yet.
    /// Whatever the answer, the tile continues unchanged — declining only means exit 3 with the
    /// usual remediation until the helper exists.
    /// </summary>
    private static async Task OfferInstallAsync(UpgradeSeams seams)
    {
        if (!seams.Interactive)
        {
            // A keybinding press: no terminal, and the day's prompt stays unspent.
            return;
        }

        var config = seams.Config.Value;
        if (!config.SchemaInstalled)
        {
            // The date is the throttle; unrecordable, every invocation would ask again.
            return;
        }

        if (config.HelperConsentGiven || config.HelperPromptLastDate == Today())
        {
            return;
        }

        // Written before the question, so an interrupted run does not ask twice in one day.
        config.SetHelperPromptLastDate(Today());
        await HelperInstall.InstallAsync(new HelperInstallSeams
        {
            SessionType = seams.SessionType,
            DataHome = seams.DataHome,
            Config = seams.Config,
            Shell = seams.Shell,
            BusAddress = seams.BusAddress,
            Interactive = true,
            Input = seams.Input,
            Output = seams.PromptOutput,
            Error = seams.Diagnostics,
        }).ConfigureAwait(false);
    }

    private static string Today() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>`null` when either side is not a dotted numeric version.</summary>
    internal static VersionDirection? Compare(string running, string embedded) =>
        ParseSemver(running) is { } runningVersion && ParseSemver(embedded) is { } embeddedVersion
            ? runningVersion.CompareTo(embeddedVersion) switch
            {
                < 0 => VersionDirection.Older,
                > 0 => VersionDirection.Newer,
                _ => VersionDirection.Equal,
            }
            : null;

    /// <summary>`System.Version`, so the compare is parsed and AOT-safe with no new dependency.</summary>
    internal static Version? ParseSemver(string text) => Version.TryParse(text, out var version) ? version : null;

    private static async Task UpgradeAsync(UpgradeSeams seams, string running)
    {
        var embedded = seams.EmbeddedVersion;
        var upgraded = $"tiler: helper upgraded {running} → {embedded}";
        try
        {
            // Overwriting the same directory is the whole upgrade (wayland-helper.md step 4). The
            // shell only loads the new files at login, so the next press repeats this until then.
            HelperInstall.Extract(seams.DataHome);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The running helper still tiles; the next press retries the write.
            seams.Diagnostics.WriteLine(StaleWarning(running, embedded));
            return;
        }

        // The uuid is normally listed already, so this rewrites the same list; the files are
        // load-bearing, the manager call is best-effort exactly as in an install (step 5).
        HelperInstall.SetEnabledExtension(seams.Shell.Value, enabled: true);
        await ShellExtensionsProbe.SetExtensionEnabledAsync(seams.BusAddress, enabled: true).ConfigureAwait(false);

        if (ParseSemver(running)?.Major != ParseSemver(embedded)?.Major)
        {
            // Q4: a major difference is the proxy for "the extension API changed", which the shell
            // only picks up by loading the extension again — the user has to hear about that.
            seams.Diagnostics.WriteLine($"{upgraded}; {HelperInstall.RELOAD}");
        }
        else if (seams.Verbose)
        {
            seams.Diagnostics.WriteLine(upgraded);
        }
    }

    // The tile path's warning before this type existed, kept verbatim so a stale helper with no
    // consent reads exactly as it did.
    private static string StaleWarning(string running, string embedded) =>
        $"tiler: warning: helper version {running}, expected {embedded}; continuing";
}
