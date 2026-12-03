using Tiler.Config;
using Tiler.Engine;

namespace Tiler.Gui;

/// <summary>What the Shortcuts frame paints for one position.</summary>
internal sealed record ShortcutsRowState(Position Position, bool SwitchOn, string Binding, string? ConflictOwner);

/// <summary>
/// The Shortcuts frame's semantics without GTK (docs/features/settings-dialog.md § Dialog scope 2).
/// Every edit writes through immediately to both stores — the app schema, where `keybinding-&lt;position&gt;`
/// keeps the user's last binding and `enabled-positions` the switch, and the GNOME custom-keybinding
/// entry, where an empty `binding` is how a disabled shortcut stays listed while staying inert
/// (docs/features/keybindings.md § Lifecycle). Without GNOME's media-keys schemas there is no entry to
/// edit, so every row reads Disabled and every action is a no-op.
/// </summary>
internal sealed class ShortcutsController
{
    private const string EMPTY_BINDING = "";

    private readonly IConfig _config;
    private readonly IKeybindingStore _store;
    private readonly IKeybindingManager _manager;

    public ShortcutsController(IConfig config, IKeybindingStore store, IKeybindingManager manager)
    {
        _config = config;
        _store = store;
        _manager = manager;
    }

    /// <summary>Every row, read from the GNOME entries — what the shell actually runs, not what we recorded.</summary>
    public IReadOnlyList<ShortcutsRowState> Refresh() => [.. ConfigDefaults.Positions.Select(State)];

    /// <summary>Switch flipped: the record survives either way, so re-enabling restores the user's own binding.</summary>
    public ShortcutsRowState Toggle(Position position, bool enabled)
    {
        if (!_store.SchemaInstalled)
        {
            return State(position);
        }

        _manager.SetBinding(position, enabled ? _config.KeybindingFor(position) : EMPTY_BINDING);
        _config.SetEnabled(position, enabled);
        return State(position);
    }

    /// <summary>
    /// A captured accelerator. Written through even when another entry already owns it: GNOME permits
    /// duplicate custom accelerators, so the row goes amber and names the owner instead of refusing
    /// the user's explicit choice.
    /// </summary>
    public ShortcutsRowState Capture(Position position, string accelerator)
    {
        if (!_store.SchemaInstalled)
        {
            return State(position);
        }

        _config.SetKeybinding(position, accelerator);
        _manager.SetBinding(position, accelerator);
        _config.SetEnabled(position, true);
        return State(position);
    }

    /// <summary>Escape in the capture box; the same inactive-but-recorded state as toggling off.</summary>
    public ShortcutsRowState Clear(Position position)
    {
        if (!_store.SchemaInstalled)
        {
            return State(position);
        }

        _manager.SetBinding(position, EMPTY_BINDING);
        _config.SetEnabled(position, false);
        return State(position);
    }

    /// <summary>
    /// Reinstalls every default. A default another entry already owns is skipped and returned: defaults
    /// are suggestions, never a claim over someone's shortcut (docs/features/keybindings.md).
    /// </summary>
    public IReadOnlyList<KeybindingConflict> ResetToDefaults()
    {
        if (!_store.SchemaInstalled)
        {
            return [];
        }

        var skipped = new List<KeybindingConflict>();
        foreach (var position in ConfigDefaults.Positions)
        {
            var binding = ConfigDefaults.Keybindings[position];
            if (Owner(position, binding) is { } owner)
            {
                skipped.Add(new KeybindingConflict(position, binding, owner));
                continue;
            }

            _config.SetKeybinding(position, binding);
            _manager.SetBinding(position, binding);
            _config.SetEnabled(position, true);
        }

        return skipped;
    }

    /// <summary>
    /// Drops our GNOME entries but keeps every record, so the switches read off and a later toggle-on
    /// still has the user's binding to restore.
    /// </summary>
    public KeybindingRemovalReport RemoveAll()
    {
        if (!_store.SchemaInstalled)
        {
            return new KeybindingRemovalReport([]);
        }

        var report = _manager.RemoveAll();
        foreach (var position in ConfigDefaults.Positions)
        {
            _config.SetEnabled(position, false);
        }

        return report;
    }

    private ShortcutsRowState State(Position position)
    {
        // Without GNOME's media-keys schemas there is no entry to read, and looking one up is a fatal
        // GLib error (GirCoreKeybindingStore). Every row reads Disabled instead of aborting the dialog,
        // the same degradation `doctor`, `--install-keybindings` and `FirstRun` guard for.
        if (!_store.SchemaInstalled)
        {
            return new ShortcutsRowState(position, false, EMPTY_BINDING, null);
        }

        var binding = _store.GetEntryString(KeybindingManager.PathFor(position), KeybindingManager.BINDING_KEY);
        return new ShortcutsRowState(position, _config.EnabledPositions.Contains(position), binding,
            Owner(position, binding));
    }

    /// <summary>The entry already using <paramref name="binding"/>; this row's own entry never counts.</summary>
    private string? Owner(Position position, string binding) =>
        binding.Length == 0
            ? null
            : KeybindingManager.Conflict(_store, binding, KeybindingManager.PathFor(position));
}
