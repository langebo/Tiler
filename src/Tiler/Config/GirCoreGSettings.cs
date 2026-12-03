using Gio;

namespace Tiler.Config;

/// <summary>
/// The real store: GSettings reads and writes under /dev/blange/tiler/. GirCore only resolves
/// libgio once its module initializer has run, and <see cref="Settings.New"/> is a fatal GLib
/// error when the schema is not installed — so the schema is looked up first and a missing one
/// degrades to the built-in defaults instead of aborting the process.
/// </summary>
internal sealed class GirCoreGSettings : IGSettings
{
    private readonly Settings? _settings;

    private GirCoreGSettings(Settings? settings) => _settings = settings;

    public event Action<string>? KeyChanged;

    public bool SchemaInstalled => _settings is not null;

    public string GetString(string key) => _settings!.GetString(key);

    public string[] GetStrv(string key) => _settings!.GetStrv(key);

    public bool GetBoolean(string key) => _settings!.GetBoolean(key);

    public void SetString(string key, string value) => _settings!.SetString(key, value);

    public void SetStrv(string key, string[] values) => _settings!.SetStrv(key, values);

    public void SetBoolean(string key, bool value) => _settings!.SetBoolean(key, value);

    public static GirCoreGSettings Open() => Open(ConfigDefaults.SchemaId);

    /// <summary>
    /// An external schema (`org.gnome.shell` for install-helper) opens the same way: looked up
    /// first, so a missing one degrades to "not installed" instead of <see cref="Settings.New"/>'s
    /// fatal GLib error.
    /// </summary>
    public static GirCoreGSettings Open(string schemaId)
    {
        Gio.Module.Initialize();
        var installed = SettingsSchemaSource.GetDefault()?.Lookup(schemaId, recursive: true) is not null;
        var settings = installed ? Settings.New(schemaId) : null;
        var store = new GirCoreGSettings(settings);
        if (settings is not null)
        {
            settings.OnChanged += (_, args) => store.KeyChanged?.Invoke(args.Key);
        }

        return store;
    }
}
