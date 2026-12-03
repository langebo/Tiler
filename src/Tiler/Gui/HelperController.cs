using Tiler.Backends;
using Tiler.Config;

namespace Tiler.Gui;

/// <summary>
/// What one Helper action produced: the exit code `tiler install-helper` would have returned, the
/// lines it printed, and whether the shell has to be restarted before the helper can answer.
/// </summary>
internal sealed record HelperActionResult(int Exit, IReadOnlyList<string> Lines, bool RestartNeeded);

/// <summary>
/// The Helper frame's decisions without GTK (docs/features/settings-dialog.md § Dialog scope 3):
/// whether the frame exists, which verdict it paints, when the pre-consent explainer shows, and what
/// an install or uninstall produced. Both actions run the untouched
/// <see cref="HelperInstall.RunAsync(HelperInstallSeams)"/> path, so the dialog and
/// `tiler install-helper` share one consent record and one guard.
/// </summary>
internal sealed class HelperController(IConfig config, Func<HelperInstallSeams> seams)
{
    internal const string RESTART_INSTRUCTION =
        "log out and back in so the shell loads the new extension, then reopen this window";

    internal const string REPO_URL = "https://github.com/langebo/Tiler";

    /// <summary>
    /// wayland-helper.md step 2's last two lines — what the extension can do, and that nothing leaves
    /// the machine — reused verbatim so the dialog and the CLI cannot say different things.
    /// </summary>
    public static IReadOnlyList<string> ExplainerLines { get; } =
        [HelperInstall.ConsentLines[3], HelperInstall.ConsentLines[4]];

    /// <summary>The frame exists for the one session it can fix, and nowhere else.</summary>
    public static bool Visible(string? sessionType) =>
        SessionDetector.Resolve(sessionType) == BackendKind.Wayland;

    /// <summary>The Helper line of the Status section, so both frames show doctor's one verdict.</summary>
    public static StatusRow Compose(IReadOnlyList<DoctorRow> rows) =>
        StatusModel.Compose(rows).First(row => row.Label == nameof(Subsystem.Helper));

    public bool ShowExplainer => !config.HelperConsentGiven;

    /// <summary>Install and reinstall are the same overwrite (wayland-helper.md step 4).</summary>
    public Task<HelperActionResult> InstallAsync(Action<TimeSpan>? progress = null) =>
        RunAsync(remove: false, progress);

    public Task<HelperActionResult> RemoveAsync() => RunAsync(remove: true, progress: null);

    private async Task<HelperActionResult> RunAsync(bool remove, Action<TimeSpan>? progress)
    {
        var source = seams();
        var output = new StringWriter();
        var error = new StringWriter();
        var delay = source.Delay;
        var elapsed = TimeSpan.Zero;

        var exit = await HelperInstall.RunAsync(source with
        {
            // The explainer plus the Install click is the dialog's consent, so nothing here waits for
            // a terminal; InstallAsync still records the answer, which is why the CLI and the dialog
            // cannot diverge on a re-consent.
            Yes = true,
            Interactive = false,
            Remove = remove,
            Output = output,
            Error = error,
            // The verify loop's only granularity: elapsed time, reported before each poll sleeps.
            Delay = next =>
            {
                elapsed += next;
                progress?.Invoke(elapsed);
                return delay(next);
            },
        }).ConfigureAwait(false);

        return new HelperActionResult(exit, Lines(output, error), RestartNeeded: exit == 3);
    }

    private static IReadOnlyList<string> Lines(StringWriter output, StringWriter error) =>
        [.. $"{output}{error}".Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
