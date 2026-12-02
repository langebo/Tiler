using Tiler.Config;
using Tiler.Engine;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// The persistence contract from docs/features/settings-config.md: reads see what was written, a
/// store with older data keeps it, and a newly added key reads its default.
/// </summary>
public sealed class GSettingsConfigTests
{
    private readonly FakeGSettings _store = new();

    [Fact]
    public void EmptyStore_ServesTheBuiltInDefaults()
    {
        var config = Config(_store);

        Assert.Equal(ConfigDefaults.Positions.ToHashSet(), config.EnabledPositions);
        foreach (var position in ConfigDefaults.Positions)
        {
            Assert.Equal(ConfigDefaults.Keybindings[position], config.KeybindingFor(position));
        }

        Assert.False(config.HelperConsentGiven);
        Assert.True(config.SchemaInstalled);
    }

    [Fact]
    public void WrittenValues_SurviveIntoTheNextProcess()
    {
        var config = Config(_store);
        config.SetKeybinding(Position.Full, "<Super>F5");
        config.SetEnabled(Position.MiddleThird, enabled: true);
        config.SetHelperConsentGiven(true);

        var restarted = Config(_store);

        Assert.Equal("<Super>F5", restarted.KeybindingFor(Position.Full));
        Assert.Contains(Position.MiddleThird, restarted.EnabledPositions);
        Assert.True(restarted.HelperConsentGiven);
        Assert.Equal("<Super>F5", Assert.IsType<string>(_store.Values["keybinding-full"]));
        Assert.Equal(ConfigDefaults.EnabledPositions, Assert.IsType<string[]>(_store.Values["enabled-positions"]));
    }

    [Fact]
    public void SetEnabled_AddsAndRemovesWithoutTouchingTheOtherValues()
    {
        var config = Config(_store);
        config.SetKeybinding(Position.LeftHalf, "<Super>H");

        config.SetEnabled(Position.Full, enabled: false);
        Assert.Equal(ConfigDefaults.Positions.Where(p => p != Position.Full), config.EnabledPositions.Order());

        config.SetEnabled(Position.Full, enabled: true);
        Assert.Equal(ConfigDefaults.EnabledPositions, Assert.IsType<string[]>(_store.Values["enabled-positions"]));
        Assert.Equal("<Super>H", config.KeybindingFor(Position.LeftHalf));
    }

    [Fact]
    public void StoredEnabledPositions_IgnoreTokensThisBuildDoesNotKnow()
    {
        _store.Values[ConfigDefaults.EnabledPositionsKey] = new[] { "full", "middle-fifth" };

        var config = Config(_store);

        Assert.Equal(new HashSet<Position> { Position.Full }, config.EnabledPositions);
    }

    [Fact]
    public void OlderData_PlusAKeyAddedLater_ReadsTheNewKeyFromDefaults()
    {
        _store.Values[ConfigDefaults.EnabledPositionsKey] = new[] { "full", "left-half" };
        _store.Values["keybinding-full"] = "<Super>Return";

        var config = Config(_store);

        Assert.Equal(new HashSet<Position> { Position.Full, Position.LeftHalf }, config.EnabledPositions);
        Assert.Equal("<Super><Ctrl>bracketright", config.KeybindingFor(Position.MiddleHalf));
        Assert.Equal("<Super>Return", config.KeybindingFor(Position.Full));
    }

    [Fact]
    public void HelperPromptLastDate_RoundTripsAndDefaultsToEmpty()
    {
        var config = Config(_store);
        Assert.Equal("", config.HelperPromptLastDate);

        config.SetHelperPromptLastDate("2026-02-14");

        Assert.Equal("2026-02-14", Config(_store).HelperPromptLastDate);
        Assert.Equal("2026-02-14", Assert.IsType<string>(_store.Values[ConfigDefaults.HelperPromptLastDateKey]));
    }

    private static GSettingsConfig Config(IGSettings store) => new(store, TextWriter.Null);
}
