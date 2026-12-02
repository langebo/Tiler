using Tiler.Config;
using Tiler.Engine;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// The lifecycle from docs/features/keybindings.md: create-if-missing, defaults are suggestions,
/// a user-edited binding is never rewritten, command repair only, and removal touches only the
/// entries whose command still matches our template.
/// </summary>
public sealed class KeybindingManagerTests
{
    private const string FLATPAK_COMMAND = "flatpak run dev.blange.tiler";

    private readonly FakeKeybindingStore _store = new();

    [Fact]
    public void EnsureAll_FirstRun_CreatesEveryPositionWithItsDefault()
    {
        var report = Manager().EnsureAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Created);
        Assert.Empty(report.Repaired);
        Assert.Empty(report.SkippedConflicts);
        Assert.Equal(ConfigDefaults.Positions.Select(KeybindingManager.PathFor), _store.Paths);
        foreach (var position in ConfigDefaults.Positions)
        {
            var path = KeybindingManager.PathFor(position);
            Assert.Equal($"tiler-{ConfigDefaults.Token(position)}", _store.GetEntryString(path, "name"));
            Assert.Equal(ConfigDefaults.Keybindings[position], _store.GetEntryString(path, "binding"));
            Assert.Equal($"tiler {ConfigDefaults.Token(position)}", _store.GetEntryString(path, "command"));
        }
    }

    [Fact]
    public void EnsureAll_UserEditedBinding_IsPreservedWhileOnlyTheCommandIsRepaired()
    {
        var path = KeybindingManager.PathFor(Position.LeftHalf);
        _store.SetCustomPaths([path]);
        _store.SetEntryString(path, "name", "tiler-left-half");
        _store.SetEntryString(path, "binding", "<Super>h");
        _store.SetEntryString(path, "command", "tiler left-half --stale");

        var report = Manager().EnsureAll();

        Assert.Equal(["left-half"], report.Repaired);
        Assert.Equal("<Super>h", _store.GetEntryString(path, "binding"));
        Assert.Equal("tiler left-half", _store.GetEntryString(path, "command"));
    }

    [Fact]
    public void EnsureAll_AfterChannelChange_RepairsEveryCommandAndKeepsBindings()
    {
        Manager().EnsureAll();
        _store.SetEntryString(KeybindingManager.PathFor(Position.Full), "binding", "<Super>f");

        var report = new KeybindingManager(_store, position => $"{FLATPAK_COMMAND} {ConfigDefaults.Token(position)}")
            .EnsureAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Repaired);
        Assert.Empty(report.Created);
        foreach (var position in ConfigDefaults.Positions)
        {
            Assert.Equal($"{FLATPAK_COMMAND} {ConfigDefaults.Token(position)}",
                _store.GetEntryString(KeybindingManager.PathFor(position), "command"));
        }

        Assert.Equal("<Super>f", _store.GetEntryString(KeybindingManager.PathFor(Position.Full), "binding"));
    }

    [Fact]
    public void EnsureAll_DefaultAlreadyTakenByABuiltIn_IsSkippedAndReported()
    {
        _store.BuiltIns["switch-to-application-1"] = ["<Super>1"];

        var report = Manager().EnsureAll();

        var conflict = Assert.Single(report.SkippedConflicts);
        Assert.Equal(Position.LeftThird, conflict.Position);
        Assert.Equal("<Super>1", conflict.Binding);
        Assert.Equal("switch-to-application-1", conflict.Owner);
        Assert.DoesNotContain(KeybindingManager.PathFor(Position.LeftThird), _store.Paths);
        Assert.DoesNotContain("left-third", report.Created);
    }

    [Fact]
    public void EnsureAll_DefaultTakenByAnotherCustomEntry_IsSkippedAndNamedByItsOwner()
    {
        _store.SetCustomPaths(["/org/gnome/settings-daemon/plugins/custom-keybindings/mine/"]);
        _store.SetEntryString("/org/gnome/settings-daemon/plugins/custom-keybindings/mine/", "name", "open-files");
        _store.SetEntryString("/org/gnome/settings-daemon/plugins/custom-keybindings/mine/", "binding", "<Super>Return");

        var report = Manager().EnsureAll();

        var conflict = Assert.Single(report.SkippedConflicts);
        Assert.Equal(Position.Full, conflict.Position);
        Assert.Equal("open-files", conflict.Owner);
    }

    [Fact]
    public void EnsureAll_DefaultsOwnedByTheStockGNOMESchemas_AreSkippedAndReported()
    {
        // The values a stock GNOME 45+ session ships: the shell owns the first two Super+digit
        // slots, mutter the Super+arrow tiling keys, the desktop the Super+Alt workspace keys.
        _store.BuiltIns["toggle-tiled-left"] = ["<Super>Left"];
        _store.BuiltIns["toggle-tiled-right"] = ["<Super>Right"];
        _store.BuiltIns["switch-to-application-1"] = ["<Super>1"];
        _store.BuiltIns["switch-to-application-3"] = ["<Super>3"];
        _store.BuiltIns["switch-to-workspace-left"] = ["<Super>Page_Up", "<Super><Alt>Left"];
        _store.BuiltIns["switch-to-workspace-right"] = ["<Super>Page_Down", "<Super><Alt>Right"];

        var report = Manager().EnsureAll();

        Assert.Equal(
            [
                new KeybindingConflict(Position.LeftHalf, "<Super>Left", "toggle-tiled-left"),
                new KeybindingConflict(Position.RightHalf, "<Super>Right", "toggle-tiled-right"),
                new KeybindingConflict(Position.LeftThird, "<Super>1", "switch-to-application-1"),
                new KeybindingConflict(Position.RightThird, "<Super>3", "switch-to-application-3"),
                new KeybindingConflict(Position.LeftQuarter, "<Super><Alt>Left", "switch-to-workspace-left"),
                new KeybindingConflict(Position.RightQuarter, "<Super><Alt>Right", "switch-to-workspace-right"),
            ],
            report.SkippedConflicts);
        Assert.Equal(
            ["full", "middle-half", "middle-third", "left-two-thirds", "right-two-thirds"],
            report.Created);
        foreach (var conflict in report.SkippedConflicts)
        {
            Assert.DoesNotContain(KeybindingManager.PathFor(conflict.Position), _store.Paths);
        }
    }

    [Fact]
    public void EnsureAll_UnboundDefault_IsCreatedWithoutScanningForConflicts()
    {
        // An entry holding the empty accelerator must not make the unbound positions look taken.
        _store.BuiltIns["some-key"] = [""];

        var report = Manager().EnsureAll();

        Assert.Contains("middle-half", report.Created);
        Assert.Contains("middle-third", report.Created);
        Assert.Equal("", _store.GetEntryString(KeybindingManager.PathFor(Position.MiddleHalf), "binding"));
        Assert.Empty(report.SkippedConflicts);
    }

    [Fact]
    public void SetBinding_DisableThenEnable_KeepsTheEntryAndRoundTrips()
    {
        var manager = Manager();
        manager.EnsureAll();
        var path = KeybindingManager.PathFor(Position.LeftHalf);

        manager.SetBinding(Position.LeftHalf, "");
        Assert.Equal("", _store.GetEntryString(path, "binding"));
        Assert.Contains(path, _store.Paths);

        manager.SetBinding(Position.LeftHalf, ConfigDefaults.Keybindings[Position.LeftHalf]);
        Assert.Equal("<Super>Left", _store.GetEntryString(path, "binding"));
    }

    [Fact]
    public void SetBinding_OnAPositionEnsureAllSkipped_ListsTheEntryTheUserAskedFor()
    {
        _store.BuiltIns["switch-to-application-1"] = ["<Super>1"];
        var manager = Manager();
        manager.EnsureAll();

        manager.SetBinding(Position.LeftThird, "<Super><Shift>1");

        var path = KeybindingManager.PathFor(Position.LeftThird);
        Assert.Contains(path, _store.Paths);
        Assert.Equal("<Super><Shift>1", _store.GetEntryString(path, "binding"));
        Assert.Equal("tiler left-third", _store.GetEntryString(path, "command"));
    }

    [Fact]
    public void RemoveAll_RemovesOnlyTemplateMatchesAndLeavesForeignShortcutsUntouched()
    {
        var foreign = "/org/gnome/settings-daemon/plugins/custom-keybindings/mine/";
        var hacked = KeybindingManager.PathFor(Position.LeftQuarter);
        var manager = Manager();
        manager.EnsureAll();
        _store.SetEntryString(foreign, "name", "open-files");
        _store.SetEntryString(foreign, "binding", "<Super>b");
        _store.SetEntryString(foreign, "command", "firefox");
        _store.SetCustomPaths([.. _store.Paths, foreign]);
        _store.SetEntryString(hacked, "command", "my-own-script");
        var foreignBefore = string.Join("|", _store.Entries[foreign].OrderBy(pair => pair.Key)
            .Select(pair => $"{pair.Key}={pair.Value}"));

        var report = manager.RemoveAll();

        Assert.Equal(ConfigDefaults.Positions.Where(position => position is not Position.LeftQuarter)
            .Select(ConfigDefaults.Token), report.Removed);
        Assert.Equal(foreignBefore, string.Join("|", _store.Entries[foreign].OrderBy(pair => pair.Key)
            .Select(pair => $"{pair.Key}={pair.Value}")));
        // The user's own command keeps its entry (unlisted keys stay, the path is simply dropped).
        Assert.Contains(hacked, _store.Paths);
        Assert.Equal([hacked, foreign], _store.Paths);
        Assert.DoesNotContain(KeybindingManager.PathFor(Position.Full), _store.Entries.Keys);
    }

    [Fact]
    public void EnsureAll_Repeated_ConvergesToIdenticalState()
    {
        _store.BuiltIns["switch-to-application-1"] = ["<Super>1"];
        var manager = Manager();
        manager.EnsureAll();
        var first = Snapshot();

        for (var run = 0; run < 4; run++)
        {
            manager.EnsureAll();
        }

        Assert.Equal(first, Snapshot());
    }

    private KeybindingManager Manager() => new(_store);

    /// <summary>Paths in order plus every entry key, so any drift between runs shows up as a diff.</summary>
    private string Snapshot() => string.Join(Environment.NewLine,
        [
            string.Join(",", _store.Paths),
            .. _store.Entries.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + " " + string.Join(" ", pair.Value.OrderBy(entry => entry.Key)
                    .Select(entry => $"{entry.Key}={entry.Value}"))),
        ]);
}
