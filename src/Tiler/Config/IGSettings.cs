namespace Tiler.Config;

/// <summary>
/// The slice of GSettings the config layer needs, in primitive types only: the tests drive a fake
/// store, so `dotnet test` needs neither a schema nor a display.
/// </summary>
internal interface IGSettings
{
    /// <summary>Raises the written key's name, for the dialog's refresh (settings-dialog.md ## Behavior).</summary>
    event Action<string>? KeyChanged;

    bool SchemaInstalled { get; }

    string GetString(string key);

    string[] GetStrv(string key);

    bool GetBoolean(string key);

    void SetString(string key, string value);

    void SetStrv(string key, string[] values);

    void SetBoolean(string key, bool value);
}
