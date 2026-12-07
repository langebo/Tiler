using Tiler.Engine;

namespace Tiler.Config;

internal interface IKeybindingManager
{
    /// <summary>Create-if-missing, repair-only: see docs/features/keybindings.md ## Lifecycle.</summary>
    KeybindingInstallReport EnsureAll();

    void SetBinding(Position position, string accelerator);

    /// <summary>Removes only the entries this app created (path prefix + our command template).</summary>
    KeybindingRemovalReport RemoveAll();
}

/// <summary>`Owner` is the entry whose accelerator the skipped default would have stolen.</summary>
internal sealed record KeybindingConflict(Position Position, string Binding, string Owner);

internal sealed record KeybindingInstallReport(
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Repaired,
    IReadOnlyList<KeybindingConflict> SkippedConflicts);

internal sealed record KeybindingRemovalReport(IReadOnlyList<string> Removed);

/// <summary>
/// Owns the app's GNOME custom shortcuts (docs/features/keybindings.md): one entry per position at
/// a fixed path, defaults are suggestions, a user-edited `binding` is never rewritten, and removal
/// touches only the entries whose command still matches our template.
/// </summary>
internal sealed class KeybindingManager : IKeybindingManager
{
    internal const string PATH_PREFIX = "/org/gnome/settings-daemon/plugins/custom-keybindings/tiler-";
    private const string NAME_KEY = "name";
    internal const string BINDING_KEY = "binding";
    internal const string COMMAND_KEY = "command";

    private readonly IKeybindingStore _store;
    private readonly InstallChannel _channel;

    /// <param name="channel">
    /// The install channel in use. It decides the command line written into each entry (cli.md
    /// ## Behavior contract), so the manager composes that line itself.
    /// </param>
    public KeybindingManager(IKeybindingStore store, InstallChannel channel = InstallChannel.System)
    {
        _store = store;
        _channel = channel;
    }

    private string CommandFor(Position position) =>
        $"{InstallChannels.CommandPrefix(_channel)} {ConfigDefaults.Token(position)}";

    internal static string PathFor(Position position) => $"{PATH_PREFIX}{ConfigDefaults.Token(position)}/";

    internal static string NameFor(Position position) => $"tiler-{ConfigDefaults.Token(position)}";

    public KeybindingInstallReport EnsureAll()
    {
        if (!_store.SchemaInstalled)
        {
            return new KeybindingInstallReport([], [], []);
        }

        var paths = _store.GetCustomPaths().ToList();
        var created = new List<string>();
        var repaired = new List<string>();
        var conflicts = new List<KeybindingConflict>();

        // Healing pass, and the reason this command reads raw rather than through the edit guard:
        // an entry whose path fell out of `custom-keybindings` keeps its block but is inert, and
        // the guard refuses every write on that state — so `--install-keybindings`, whose whole job
        // is repairing it, must re-list instead of refuse (the dialog's SetBinding keeps refusing).
        var unlisted = ConfigDefaults.Positions
            .Where(position => !paths.Contains(PathFor(position))
                && _store.GetEntryString(PathFor(position), COMMAND_KEY).Length > 0)
            .ToList();
        if (unlisted.Count > 0)
        {
            paths.AddRange(unlisted.Select(PathFor));
            _store.SetCustomPaths([.. paths]);
            repaired.AddRange(unlisted.Select(ConfigDefaults.Token));
        }

        foreach (var position in ConfigDefaults.Positions)
        {
            var path = PathFor(position);
            if (paths.Contains(path))
            {
                // The user owns `binding`; only our own command line is repaired.
                if (_store.GetEntryString(path, COMMAND_KEY) != CommandFor(position))
                {
                    _store.SetEntryString(path, COMMAND_KEY, CommandFor(position));
                    // A re-listed path above may already carry the token.
                    if (!repaired.Contains(ConfigDefaults.Token(position)))
                    {
                        repaired.Add(ConfigDefaults.Token(position));
                    }
                }

                continue;
            }

            var binding = ConfigDefaults.Keybindings[position];
            if (binding.Length > 0 && Conflict(_store, binding) is { } owner)
            {
                conflicts.Add(new KeybindingConflict(position, binding, owner));
                continue;
            }

            paths.Add(path);
            _store.SetCustomPaths([.. paths]);
            _store.SetEntryString(path, NAME_KEY, NameFor(position));
            _store.SetEntryString(path, BINDING_KEY, binding);
            _store.SetEntryString(path, COMMAND_KEY, CommandFor(position));
            created.Add(ConfigDefaults.Token(position));
        }

        return new KeybindingInstallReport(created, repaired, conflicts);
    }

    public void SetBinding(Position position, string accelerator)
    {
        if (!_store.SchemaInstalled)
        {
            return;
        }

        var path = PathFor(position);
        var paths = CurrentPaths();
        if (!paths.Contains(path))
        {
            // An explicit binding wins over EnsureAll's conflict skip: an unlisted group is inert.
            var listed = new List<string>(paths) { path };
            _store.SetCustomPaths([.. listed]);
            // Tripwire only, no retry: a backend that kept none of our paths is a second lifetime
            // bug, and rewriting would just corrupt again.
            if (!_store.GetCustomPaths().ToHashSet().SetEquals(listed))
            {
                throw new KeybindingListInconsistent();
            }

            _store.SetEntryString(path, NAME_KEY, NameFor(position));
            _store.SetEntryString(path, COMMAND_KEY, CommandFor(position));
        }

        _store.SetEntryString(path, BINDING_KEY, accelerator);
    }

    /// <summary>
    /// The edit path's list read, fail-closed. TL-506 measured a stale read truncating
    /// `custom-keybindings` to one path while every entry block survived; a path whose `command`
    /// still lives but whose list entry is gone is that signature, so an edit on top of it would
    /// drop the user's other shortcuts. Nothing is written then; the caller reports it. Only the
    /// edit refuses: `EnsureAll` heals the same state instead, or the user would be stuck with a
    /// live command no command can repair.
    /// </summary>
    private string[] CurrentPaths()
    {
        var paths = _store.GetCustomPaths();
        var listed = paths.ToHashSet();
        var unlisted = ConfigDefaults.Positions.Select(PathFor)
            .Where(path => !listed.Contains(path) && _store.GetEntryString(path, COMMAND_KEY).Length > 0)
            .ToList();
        if (unlisted.Count > 0)
        {
            throw new KeybindingListUnreadable(unlisted);
        }

        return paths;
    }

    public KeybindingRemovalReport RemoveAll()
    {
        if (!_store.SchemaInstalled)
        {
            return new KeybindingRemovalReport([]);
        }

        var paths = _store.GetCustomPaths().ToList();
        var removedPaths = new List<string>();
        var removed = new List<string>();
        foreach (var position in ConfigDefaults.Positions)
        {
            var path = PathFor(position);
            // Template match: an entry the user repointed at their own command is theirs, not ours.
            if (!paths.Contains(path)
                || !InstallChannels.IsOurCommand(_store.GetEntryString(path, COMMAND_KEY),
                    ConfigDefaults.Token(position)))
            {
                continue;
            }

            paths.Remove(path);
            removedPaths.Add(path);
            removed.Add(ConfigDefaults.Token(position));
        }

        if (removedPaths.Count == 0)
        {
            return new KeybindingRemovalReport([]);
        }

        // Unlist first: an entry whose keys are reset while still listed would be a dead shortcut.
        _store.SetCustomPaths([.. paths]);
        foreach (var path in removedPaths)
        {
            _store.ResetEntry(path);
        }

        return new KeybindingRemovalReport(removed);
    }

    /// <summary>
    /// The entry that already owns <paramref name="binding"/>, or null. Shared with `doctor`, which
    /// reports the same conflict this manager would skip on; the dialog passes the row's own path as
    /// <paramref name="exceptPath"/> so a binding it just wrote does not report itself as the owner.
    /// </summary>
    internal static string? Conflict(IKeybindingStore store, string binding, string? exceptPath = null)
    {
        foreach (var (name, accelerators) in store.BuiltInBindings())
        {
            if (accelerators.Contains(binding))
            {
                return name;
            }
        }

        foreach (var path in store.GetCustomPaths())
        {
            if (path == exceptPath || store.GetEntryString(path, BINDING_KEY) != binding)
            {
                continue;
            }

            return store.GetEntryString(path, NAME_KEY) is { Length: > 0 } name ? name : path;
        }

        return null;
    }
}
