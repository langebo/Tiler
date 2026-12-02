namespace Tiler.Config;

/// <summary>
/// The slice of the GNOME shortcut schemas the manager needs, in primitive types only, so the
/// tests drive a fake store and `dotnet test` needs neither a schema nor a session bus.
/// `org.gnome.settings-daemon.plugins.media-keys` holds the array of custom-keybinding *paths*;
/// each path is its own relocatable `...media-keys.custom-keybinding` group.
/// </summary>
internal interface IKeybindingStore
{
    bool SchemaInstalled { get; }

    string[] GetCustomPaths();

    void SetCustomPaths(string[] paths);

    /// <summary>
    /// The accelerator arrays of the built-in shortcuts (media-keys plus wm.keybindings), key name
    /// to accelerators — the set a new default must not collide with.
    /// </summary>
    IReadOnlyList<KeyValuePair<string, string[]>> BuiltInBindings();

    string GetEntryString(string path, string key);

    void SetEntryString(string path, string key, string value);

    /// <summary>Drops our keys from the path, so an unlisted entry leaves no copy of our command behind.</summary>
    void ResetEntry(string path);
}
