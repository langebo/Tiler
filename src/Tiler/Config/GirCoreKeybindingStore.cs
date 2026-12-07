using GLib;

namespace Tiler.Config;

/// <summary>
/// The real store: the media-keys root schema plus one relocatable
/// `...media-keys.custom-keybinding` settings object per path. Both schemas are looked up before
/// use for the same reason as <see cref="GirCoreGSettings"/>: <c>Settings.New</c> is a fatal GLib
/// error when the schema is missing, and an install without media-keys must degrade to "not
/// installed" instead of aborting the process.
/// </summary>
internal sealed class GirCoreKeybindingStore : IKeybindingStore
{
    internal const string MEDIA_KEYS_SCHEMA_ID = "org.gnome.settings-daemon.plugins.media-keys";
    internal const string CUSTOM_KEYBINDING_SCHEMA_ID =
        "org.gnome.settings-daemon.plugins.media-keys.custom-keybinding";
    internal const string CUSTOM_PATHS_KEY = "custom-keybindings";

    /// <summary>
    /// Every schema that ships GNOME's own accelerators. A default that collides with any of these
    /// is a shortcut the shell cannot grab: stock GNOME 45+ owns `&lt;Super&gt;Left`/`Right`
    /// (mutter toggle-tiled), `&lt;Super&gt;1`/`3` (shell switch-to-application) and
    /// `&lt;Super&gt;&lt;Alt&gt;Left`/`Right` (wm switch-to-workspace).
    /// </summary>
    private static readonly string[] BUILT_IN_SCHEMA_IDS =
    [
        MEDIA_KEYS_SCHEMA_ID,
        "org.gnome.desktop.wm.keybindings",
        "org.gnome.mutter.keybindings",
        "org.gnome.mutter.wayland.keybindings",
        "org.gnome.shell.keybindings",
    ];

    /// <summary>The relocatable schema's keys; an entry is removed by resetting exactly its own keys.</summary>
    private static readonly string[] ENTRY_KEYS = ["name", "binding", "command"];

    /// <summary>
    /// One store per process: every caller — the dialog's 5 s Status gather included — reuses the
    /// same native settings objects. A store built per gather was collected while its `GSettings`
    /// still had signal connections, which gircore logged 289 times in one batch during the TL-506
    /// first run ("obsolete dotnet instance still used by native code").
    /// </summary>
    private static readonly Lazy<GirCoreKeybindingStore> SHARED = new(Create);

    private readonly Gio.Settings? _root;
    private readonly Gio.SettingsSchemaSource? _source;
    private readonly Dictionary<string, Gio.Settings> _entries = [];

    private GirCoreKeybindingStore(Gio.Settings? root, Gio.SettingsSchemaSource? source)
    {
        _root = root;
        _source = source;
    }

    public bool SchemaInstalled => _root is not null;

    public string[] GetCustomPaths() => _root!.GetStrv(CUSTOM_PATHS_KEY);

    public void SetCustomPaths(string[] paths)
    {
        _root!.SetStrv(CUSTOM_PATHS_KEY, paths);
        Gio.Settings.Sync();
    }

    public string GetEntryString(string path, string key) => Entry(path).GetString(key);

    public void SetEntryString(string path, string key, string value)
    {
        var entry = Entry(path);
        entry.SetString(key, value);
        Gio.Settings.Sync();
    }

    public void ResetEntry(string path)
    {
        var entry = Entry(path);
        foreach (var key in ENTRY_KEYS)
        {
            entry.Reset(key);
        }

        // Without the sync a dconf client that exits right after the reset drops the deletes, and
        // the entry's keys survive the unlist as dead shortcuts.
        Gio.Settings.Sync();
    }

    public IReadOnlyList<KeyValuePair<string, string[]>> BuiltInBindings() =>
        [.. BUILT_IN_SCHEMA_IDS.SelectMany(Accelerators)];

    public static GirCoreKeybindingStore Open() => SHARED.Value;

    private static GirCoreKeybindingStore Create()
    {
        Gio.Module.Initialize();
        var source = Gio.SettingsSchemaSource.GetDefault();
        // A relocatable schema is only looked up, never instantiated, until a path needs it.
        var available = source?.Lookup(MEDIA_KEYS_SCHEMA_ID, recursive: true) is not null
            && source.Lookup(CUSTOM_KEYBINDING_SCHEMA_ID, recursive: true) is not null;
        return new GirCoreKeybindingStore(
            available ? Gio.Settings.New(MEDIA_KEYS_SCHEMA_ID) : null,
            source);
    }

    /// <summary>Only the `as` keys hold accelerators; everything else here is a scalar setting.</summary>
    private IEnumerable<KeyValuePair<string, string[]>> Accelerators(string schemaId)
    {
        if (_source?.Lookup(schemaId, recursive: true) is not { } schema)
        {
            yield break;
        }

        // Disposed with the iterator: a transient wrapper left to the finaliser is exactly the
        // native-held-instance warning above.
        using var settings = Gio.Settings.New(schemaId);
        foreach (var key in settings.ListKeys())
        {
            // The custom-keybindings array holds paths, not accelerators (it is our own store).
            if (key == CUSTOM_PATHS_KEY)
            {
                continue;
            }

            using var type = schema.GetKey(key).GetValueType();
            if (type.DupString() == "as")
            {
                yield return new(key, settings.GetStrv(key));
            }
        }
    }

    private Gio.Settings Entry(string path)
    {
        // The shared store outlives the gather thread that reads it, so the cache is guarded.
        lock (_entries)
        {
            if (!_entries.TryGetValue(path, out var entry))
            {
                entry = Gio.Settings.NewWithPath(CUSTOM_KEYBINDING_SCHEMA_ID, path);
                _entries[path] = entry;
            }

            return entry;
        }
    }
}
