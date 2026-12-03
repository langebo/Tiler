using Tiler.Config;
using Tiler.Engine;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// A broken config install must not break the CLI: docs/features/settings-config.md says a missing
/// schema means one warning plus built-in defaults, never a crash and never a non-zero exit.
/// </summary>
public sealed class ConfigDegradationTests
{
    private readonly FakeGSettings _store = new();
    private readonly StringWriter _warning = new();

    [Fact]
    public void MissingSchema_WarnsOnceAndServesTheDefaults()
    {
        _store.SchemaInstalled = false;

        var config = new GSettingsConfig(_store, _warning);

        Assert.False(config.SchemaInstalled);
        Assert.Equal(ConfigDefaults.Positions.ToHashSet(), config.EnabledPositions);
        Assert.Equal("<Super><Ctrl>Return", config.KeybindingFor(Position.Full));
        Assert.False(config.HelperConsentGiven);
        Assert.Equal(
            "tiler: settings schema not installed, run `tiler doctor`; using built-in defaults" + Environment.NewLine,
            _warning.ToString());
    }

    [Fact]
    public void MissingSchema_WritesAreNoOpsAndDoNotThrow()
    {
        _store.SchemaInstalled = false;
        var config = new GSettingsConfig(_store, _warning);

        config.SetKeybinding(Position.Full, "<Super>F5");
        config.SetEnabled(Position.Full, enabled: false);
        config.SetHelperConsentGiven(true);

        Assert.Empty(_store.Values);
    }

    [Fact]
    public void PresentSchema_DoesNotWarn()
    {
        _ = new GSettingsConfig(_store, _warning);

        Assert.Equal("", _warning.ToString());
    }

    [Fact]
    public void CorruptStoredValue_FallsBackToTheDefaultForThatKeyOnly()
    {
        _store.Values["keybinding-full"] = "<Super>F5";
        _store.Corrupt.Add(ConfigDefaults.EnabledPositionsKey);
        _store.Corrupt.Add(ConfigDefaults.HelperConsentKey);

        var config = new GSettingsConfig(_store, _warning);

        Assert.Equal(ConfigDefaults.Positions.ToHashSet(), config.EnabledPositions);
        Assert.False(config.HelperConsentGiven);
        Assert.Equal("<Super>F5", config.KeybindingFor(Position.Full));
    }

    [Fact]
    public void UnwritableStore_DoesNotThrowFromTheSetters()
    {
        var config = new GSettingsConfig(new UnwritableStore(), _warning);

        config.SetKeybinding(Position.Full, "<Super>F5");
        config.SetEnabled(Position.Full, enabled: true);
        config.SetHelperConsentGiven(true);
    }

    /// <summary>D-Bus or dconf refusing the write is a broken install, not a CLI error.</summary>
    private sealed class UnwritableStore : IGSettings
    {
        public event Action<string>? KeyChanged
        {
            add { }
            remove { }
        }

        public bool SchemaInstalled => true;

        public string GetString(string key) => "";

        public string[] GetStrv(string key) => [];

        public bool GetBoolean(string key) => false;

        public void SetString(string key, string value) => throw new InvalidOperationException(key);

        public void SetStrv(string key, string[] values) => throw new InvalidOperationException(key);

        public void SetBoolean(string key, bool value) => throw new InvalidOperationException(key);
    }
}
