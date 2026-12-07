using Tiler.Config;
using Tiler.Engine;

namespace Tiler;

/// <summary>
/// `tiler doctor --install-keybindings` / `--remove-keybindings` (docs/features/keybindings.md
/// ## Lifecycle). Conflicts are information, not a failure: the install still exits 0 so it can be
/// scripted; only a missing media-keys schema is an error (exit 7, cli.md's "doctor found broken
/// state" — a session without those schemas cannot register shortcuts at all).
/// </summary>
internal static class KeybindingCommand
{
    internal const string SCHEMA_MISSING =
        "tiler: the GNOME shortcut schemas (org.gnome.settings-daemon.plugins.media-keys) are not installed; nothing was changed";

    public static int Run(bool remove) =>
        Run(GirCoreKeybindingStore.Open(), remove, Console.Out, Console.Error,
            InstallChannels.Detect().Channel);

    internal static int Run(IKeybindingStore? store, bool remove, TextWriter output, TextWriter error,
        InstallChannel channel = InstallChannel.System)
    {
        if (store is null || !store.SchemaInstalled)
        {
            error.WriteLine(SCHEMA_MISSING);
            return 7;
        }

        IKeybindingManager manager = new KeybindingManager(store, channel);
        try
        {
            if (remove)
            {
                output.WriteLine($"removed {manager.RemoveAll().Removed.Count}");
                return 0;
            }

            var report = manager.EnsureAll();
            output.WriteLine($"created {report.Created.Count}");
            output.WriteLine($"repaired {report.Repaired.Count}");
            foreach (var conflict in report.SkippedConflicts)
            {
                output.WriteLine(
                    $"skipped {ConfigDefaults.Token(conflict.Position)} {conflict.Binding} — in use by {conflict.Owner}");
            }

            return 0;
        }
        catch (TilerException failure)
        {
            // Belt only, from before the guard was split by caller: `EnsureAll` now heals a stale
            // list instead of refusing it, so an install that raises is not expected — but a typed
            // failure still owes the reader tiler's one error line, never a stack trace.
            error.WriteLine($"tiler: {failure.Headline}: {failure.Detail}");
            return failure.ExitCode;
        }
    }
}
