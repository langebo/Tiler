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

    public bool SchemaInstalled => _settings is not null;

    public string GetString(string key) => _settings!.GetString(key);

    public string[] GetStrv(string key) => _settings!.GetStrv(key);

    public bool GetBoolean(string key) => _settings!.GetBoolean(key);

    public void SetString(string key, string value) => _settings!.SetString(key, value);

    public void SetStrv(string key, string[] values) => _settings!.SetStrv(key, values);

    public void SetBoolean(string key, bool value) => _settings!.SetBoolean(key, value);

    public static GirCoreGSettings Open()
    {
        Gio.Module.Initialize();
        var installed = SettingsSchemaSource.GetDefault()?.Lookup(ConfigDefaults.SchemaId, recursive: true) is not null;
        return new GirCoreGSettings(installed ? Settings.New(ConfigDefaults.SchemaId) : null);
    }
}
