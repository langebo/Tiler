using Tiler.Config;

namespace Tiler.Tests.Config;

/// <summary>
/// In-memory stand-in for the GNOME shortcut schemas: the `custom-keybindings` path array, the
/// per-path groups, and the built-in accelerator lists a conflict check reads. An unwritten key
/// reads "" — the real relocatable schema's default for name/binding/command — and
/// <see cref="ResetEntry"/> drops the group, so a reset key reads "" again.
/// </summary>
internal sealed class FakeKeybindingStore : IKeybindingStore
{
    public bool SchemaInstalled { get; set; } = true;

    public List<string> Paths { get; } = [];

    public Dictionary<string, Dictionary<string, string>> Entries { get; } = [];

    public Dictionary<string, string[]> BuiltIns { get; } = [];

    /// <summary>Thrown out of <see cref="GetCustomPaths"/>, i.e. a dconf this process cannot read.</summary>
    public Exception? Failure { get; set; }

    /// <summary>How many list writes the manager attempted — the fail-closed guard must attempt none.</summary>
    public int SetCustomPathsCalls { get; private set; }

    /// <summary>A backend that drops what it was given, for the post-write tripwire.</summary>
    public bool DropPathsOnWrite { get; set; }

    public string[] GetCustomPaths()
    {
        RequireSchema();
        return Failure is { } failure ? throw failure : [.. Paths];
    }

    public void SetCustomPaths(string[] paths)
    {
        RequireSchema();
        SetCustomPathsCalls++;
        Paths.Clear();
        if (!DropPathsOnWrite)
        {
            Paths.AddRange(paths);
        }
    }

    public IReadOnlyList<KeyValuePair<string, string[]>> BuiltInBindings() => [.. BuiltIns];

    public string GetEntryString(string path, string key)
    {
        RequireSchema();
        return Entries.TryGetValue(path, out var entry) && entry.TryGetValue(key, out var value) ? value : "";
    }

    public void SetEntryString(string path, string key, string value)
    {
        RequireSchema();
        if (!Entries.TryGetValue(path, out var entry))
        {
            Entries[path] = entry = [];
        }

        entry[key] = value;
    }

    public void ResetEntry(string path)
    {
        RequireSchema();
        Entries.Remove(path);
    }

    /// <summary>
    /// Every entry touch on the real store without the schema is fatal — a `_root!` dereference or a
    /// `Gio.Settings.NewWithPath` abort — so the fake fails the same way: an unguarded consumer shows
    /// up here instead of on a user's install.
    /// </summary>
    private void RequireSchema()
    {
        if (!SchemaInstalled)
        {
            throw new InvalidOperationException("the media-keys schema is not installed");
        }
    }
}
