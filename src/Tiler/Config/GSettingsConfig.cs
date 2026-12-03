using Tiler.Engine;

namespace Tiler.Config;

/// <summary>
/// GSettings-backed <see cref="IConfig"/> (docs/features/settings-config.md). A broken install must
/// never break the CLI: a missing schema or an unreadable stored value serves the built-in defaults
/// and writes become no-ops, and the one warning line goes to the writer the caller supplied.
/// </summary>
public sealed class GSettingsConfig : IConfig
{
    internal const string MISSING_SCHEMA_WARNING =
        "tiler: settings schema not installed, run `tiler doctor`; using built-in defaults";

    private readonly IGSettings _settings;

    public GSettingsConfig(TextWriter warning) : this(GirCoreGSettings.Open(), warning)
    {
    }

    internal GSettingsConfig(IGSettings settings, TextWriter warning)
    {
        _settings = settings;
        if (!settings.SchemaInstalled)
        {
            warning.WriteLine(MISSING_SCHEMA_WARNING);
        }
    }

    public bool SchemaInstalled => _settings.SchemaInstalled;

    /// <summary>
    /// The dialog's refresh trigger (settings-dialog.md ## Behavior): a key changed under the
    /// schema, whichever process wrote it.
    /// </summary>
    internal event Action<string>? KeyChanged
    {
        add => _settings.KeyChanged += value;
        remove => _settings.KeyChanged -= value;
    }

    public IReadOnlySet<Position> EnabledPositions => ParsePositions(Read(
        () => _settings.GetStrv(ConfigDefaults.EnabledPositionsKey),
        ConfigDefaults.EnabledPositions.ToArray()));

    public string KeybindingFor(Position position) =>
        Read(() => _settings.GetString(ConfigDefaults.KeyName(position)), ConfigDefaults.Keybindings[position]);

    public bool HelperConsentGiven =>
        Read(() => _settings.GetBoolean(ConfigDefaults.HelperConsentKey), ConfigDefaults.HelperConsentGiven);

    public void SetKeybinding(Position position, string accelerator) =>
        Write(() => _settings.SetString(ConfigDefaults.KeyName(position), accelerator));

    public void SetEnabled(Position position, bool enabled)
    {
        var tokens = EnabledPositions.Select(ConfigDefaults.Token).ToHashSet();
        if (enabled)
        {
            tokens.Add(ConfigDefaults.Token(position));
        }
        else
        {
            tokens.Remove(ConfigDefaults.Token(position));
        }

        Write(() => _settings.SetStrv(ConfigDefaults.EnabledPositionsKey,
            ConfigDefaults.EnabledPositions.Where(tokens.Contains).ToArray()));
    }

    public void SetHelperConsentGiven(bool v) =>
        Write(() => _settings.SetBoolean(ConfigDefaults.HelperConsentKey, v));

    /// <summary>
    /// The install stamp (settings-config.md `helper-uuid`). Not on <see cref="IConfig"/>: that
    /// surface is spec-verbatim, and only `install-helper` writes this key.
    /// </summary>
    internal void SetHelperUuid(string uuid) =>
        Write(() => _settings.SetString(ConfigDefaults.HelperUuidKey, uuid));

    /// <summary>
    /// The first-run prompt throttle (wayland-helper.md), an ISO local date so a user who declined
    /// is asked at most once a day. Off <see cref="IConfig"/> like the uuid: only the tile path
    /// writes it.
    /// </summary>
    internal string HelperPromptLastDate => Read(
        () => _settings.GetString(ConfigDefaults.HelperPromptLastDateKey), ConfigDefaults.HelperPromptLastDate);

    internal void SetHelperPromptLastDate(string date) =>
        Write(() => _settings.SetString(ConfigDefaults.HelperPromptLastDateKey, date));

    /// <summary>
    /// The stderr verbosity (settings-config.md `log-level`). Off <see cref="IConfig"/> like the uuid:
    /// only `doctor` reports it.
    /// </summary>
    internal string LogLevel => Read(
        () => _settings.GetString(ConfigDefaults.LogLevelKey), ConfigDefaults.LogLevel);

    // Unknown tokens are ignored so an older binary survives a newer schema and vice versa.
    private static HashSet<Position> ParsePositions(string[] tokens)
    {
        var positions = new HashSet<Position>();
        foreach (var token in tokens)
        {
            if (PositionParser.TryParse(token, out var position))
            {
                positions.Add(position);
            }
        }

        return positions;
    }

    /// <summary>Stored state that cannot be read is the missing-schema case one key at a time.</summary>
    private T Read<T>(Func<T> read, T fallback)
    {
        if (!_settings.SchemaInstalled)
        {
            return fallback;
        }

        try
        {
            return read();
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private void Write(Action write)
    {
        if (!_settings.SchemaInstalled)
        {
            return;
        }

        try
        {
            write();
        }
        catch (Exception)
        {
            // Same contract as reads: an unwritable store must not break the CLI.
        }
    }
}
