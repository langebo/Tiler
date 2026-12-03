using Tiler.Config;
using Tiler.Engine;
using Tiler.Gui;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The write-through contract of the Shortcuts frame (docs/features/settings-dialog.md § Behavior):
/// every switch, capture and footer action lands in both stores immediately, a disabled position
/// keeps its record, and nothing here ever overwrites an entry that is not ours.
/// </summary>
public sealed class ShortcutsControllerTests
{
    private const string FOREIGN_PATH =
        "/org/gnome/settings-daemon/plugins/custom-keybindings/foreign-app/";
    private const string FOREIGN_NAME = "foreign-app";

    private readonly FakeGSettings _settings = new();
    private readonly FakeKeybindingStore _store = new();

    [Fact]
    public void Refresh_ShowsTheBindingGnomeActuallyRuns()
    {
        Manager().EnsureAll();
        _store.SetEntryString(KeybindingManager.PathFor(Position.LeftHalf), KeybindingManager.BINDING_KEY,
            "<Super><Alt>L");

        var row = Assert.Single(Controller().Refresh(), r => r.Position == Position.LeftHalf);

        Assert.Equal("<Super><Alt>L", row.Binding);
        Assert.True(row.SwitchOn);
        Assert.Null(row.ConflictOwner);
    }

    [Fact]
    public void ToggleOff_WritesEmptyBindingAndRemovesPositionButKeepsRecord()
    {
        Manager().EnsureAll();
        Controller().Capture(Position.LeftHalf, "<Super><Alt>L");

        var row = Controller().Toggle(Position.LeftHalf, enabled: false);

        var path = KeybindingManager.PathFor(Position.LeftHalf);
        Assert.Equal("", _store.GetEntryString(path, KeybindingManager.BINDING_KEY));
        Assert.Contains(path, _store.Paths);
        Assert.False(row.SwitchOn);
        Assert.Equal("", row.Binding);
        Assert.Equal("<Super><Alt>L", Config().KeybindingFor(Position.LeftHalf));
        Assert.DoesNotContain(Position.LeftHalf, Config().EnabledPositions);
    }

    [Fact]
    public void ToggleOn_RestoresUsersLastBindingNotDefault()
    {
        Manager().EnsureAll();
        Controller().Capture(Position.LeftHalf, "<Super><Alt>L");
        Controller().Toggle(Position.LeftHalf, enabled: false);

        var row = Controller().Toggle(Position.LeftHalf, enabled: true);

        Assert.Equal("<Super><Alt>L", row.Binding);
        Assert.True(row.SwitchOn);
        Assert.NotEqual(ConfigDefaults.Keybindings[Position.LeftHalf], row.Binding);
        Assert.Contains(Position.LeftHalf, Config().EnabledPositions);
    }

    [Fact]
    public void Capture_PersistsAndSurvivesEnsureAll_NoClobber()
    {
        Manager().EnsureAll();

        var row = Controller().Capture(Position.Full, "<Super><Alt>L");

        Assert.Equal("<Super><Alt>L", row.Binding);
        Assert.Equal("<Super><Alt>L", _store.GetEntryString(KeybindingManager.PathFor(Position.Full),
            KeybindingManager.BINDING_KEY));

        // Both a fresh process (`EnsureAll` on a new manager) and a restarted dialog read the capture back.
        Manager().EnsureAll();

        Assert.Equal("<Super><Alt>L", _store.GetEntryString(KeybindingManager.PathFor(Position.Full),
            KeybindingManager.BINDING_KEY));
        Assert.Equal("<Super><Alt>L", Assert.Single(Controller().Refresh(), r => r.Position == Position.Full).Binding);
    }

    [Fact]
    public void Escape_ClearsToDisabledKeepingRecord()
    {
        Manager().EnsureAll();
        Controller().Capture(Position.RightHalf, "<Super><Alt>R");

        var row = Controller().Clear(Position.RightHalf);

        Assert.False(row.SwitchOn);
        Assert.Equal("", row.Binding);
        Assert.Equal("<Super><Alt>R", Config().KeybindingFor(Position.RightHalf));
        Assert.DoesNotContain(Position.RightHalf, Config().EnabledPositions);
    }

    [Fact]
    public void Capture_OfABindingAnotherEntryOwns_WritesThroughAndNamesTheOwner()
    {
        Manager().EnsureAll();
        AddForeignEntry("<Super><Alt>L");

        var row = Controller().Capture(Position.Full, "<Super><Alt>L");

        Assert.Equal("<Super><Alt>L", _store.GetEntryString(KeybindingManager.PathFor(Position.Full),
            KeybindingManager.BINDING_KEY));
        Assert.Equal(FOREIGN_NAME, row.ConflictOwner);
    }

    [Fact]
    public void OwnBinding_IsNotReportedAsAConflict()
    {
        Manager().EnsureAll();

        var row = Controller().Refresh().First(r => r.Position == Position.LeftHalf);

        Assert.Equal(ConfigDefaults.Keybindings[Position.LeftHalf], row.Binding);
        Assert.Null(row.ConflictOwner);
    }

    [Fact]
    public void ResetToDefaults_WritesEveryDefaultAndEnablesEveryRow()
    {
        Manager().EnsureAll();
        Controller().Capture(Position.Full, "<Super><Alt>L");
        Controller().Clear(Position.MiddleThird);

        var skipped = Controller().ResetToDefaults();

        Assert.Empty(skipped);
        foreach (var position in ConfigDefaults.Positions)
        {
            Assert.Equal(ConfigDefaults.Keybindings[position],
                _store.GetEntryString(KeybindingManager.PathFor(position), KeybindingManager.BINDING_KEY));
            Assert.Contains(position, Config().EnabledPositions);
        }

        Assert.Equal(ConfigDefaults.Keybindings[Position.Full], Config().KeybindingFor(Position.Full));
    }

    [Fact]
    public void ResetToDefaults_SkipsADefaultOwnedByAnotherEntryAndSurfacesIt()
    {
        AddForeignEntry(ConfigDefaults.Keybindings[Position.LeftHalf]);
        Manager().EnsureAll();

        var skipped = Controller().ResetToDefaults();

        var conflict = Assert.Single(skipped);
        Assert.Equal(Position.LeftHalf, conflict.Position);
        Assert.Equal(ConfigDefaults.Keybindings[Position.LeftHalf], conflict.Binding);
        Assert.Equal(FOREIGN_NAME, conflict.Owner);
        // Never overwritten: the foreign entry keeps its accelerator, and ours was never created.
        Assert.Equal(ConfigDefaults.Keybindings[Position.LeftHalf],
            _store.GetEntryString(FOREIGN_PATH, KeybindingManager.BINDING_KEY));
        Assert.Equal("", _store.GetEntryString(KeybindingManager.PathFor(Position.LeftHalf),
            KeybindingManager.BINDING_KEY));
    }

    [Fact]
    public void RemoveAll_RemovesOnlyTilerEntriesForeignEntryUntouched()
    {
        AddForeignEntry("<Super><Alt>F");
        Manager().EnsureAll();
        var before = _store.Paths.ToArray();
        Assert.Equal(ConfigDefaults.Positions.Count + 1, before.Length);

        var report = Controller().RemoveAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Removed);
        Assert.Equal(new[] { FOREIGN_PATH }, _store.Paths);
        Assert.Equal(FOREIGN_NAME, _store.GetEntryString(FOREIGN_PATH, "name"));
        Assert.Equal("<Super><Alt>F", _store.GetEntryString(FOREIGN_PATH, KeybindingManager.BINDING_KEY));
        Assert.Equal("foreign-app --tile", _store.GetEntryString(FOREIGN_PATH, KeybindingManager.COMMAND_KEY));
        // The records survive, so a later toggle-on still has something to restore.
        Assert.Empty(Config().EnabledPositions);
        Assert.Equal(ConfigDefaults.Keybindings[Position.Full], Config().KeybindingFor(Position.Full));
    }

    /// <summary>
    /// An install without GNOME's media-keys schemas: touching an entry is a fatal GLib error, so the
    /// section must degrade to "not installed" like every other store caller instead of aborting the
    /// dialog before its first frame (config-layer equivalent: ConfigDegradationTests).
    /// </summary>
    [Fact]
    public void MissingSchema_RendersDisabledRowsAndEveryActionIsANoOp()
    {
        _store.SchemaInstalled = false;
        var controller = Controller();

        Assert.All(controller.Refresh(),
            row => Assert.Equal(new ShortcutsRowState(row.Position, false, "", null), row));

        Assert.All(
        [
            controller.Toggle(Position.LeftHalf, enabled: true),
            controller.Capture(Position.LeftHalf, "<Super><Alt>L"),
            controller.Clear(Position.Full),
        ], row => Assert.Equal(new ShortcutsRowState(row.Position, false, "", null), row));
        Assert.Empty(controller.ResetToDefaults());
        Assert.Empty(controller.RemoveAll().Removed);

        // No write either: nothing to the GNOME store, and no record that would leave a switch lying.
        Assert.Empty(_store.Paths);
        Assert.Empty(_store.Entries);
        Assert.Empty(_settings.Values);
    }

    private GSettingsConfig Config() => new(_settings, TextWriter.Null);

    private KeybindingManager Manager() => new(_store);

    private ShortcutsController Controller() => new(Config(), _store, Manager());

    private void AddForeignEntry(string binding)
    {
        _store.SetCustomPaths([.. _store.GetCustomPaths(), FOREIGN_PATH]);
        _store.SetEntryString(FOREIGN_PATH, "name", FOREIGN_NAME);
        _store.SetEntryString(FOREIGN_PATH, KeybindingManager.BINDING_KEY, binding);
        _store.SetEntryString(FOREIGN_PATH, KeybindingManager.COMMAND_KEY, "foreign-app --tile");
    }
}
