using System.Diagnostics;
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
    public void EnsureAll_UnlistedPathWithEmptyCommand_IsRecreatedNotRejected()
    {
        // The fail-closed guard in CurrentPaths() must not swallow doctor's repair path: an entry
        // whose block is still there but has no command is inert, not the truncation signature.
        var path = KeybindingManager.PathFor(Position.LeftHalf);
        _store.SetEntryString(path, "name", "tiler-left-half");
        _store.SetEntryString(path, "binding", "<Super>h");

        var report = Manager().EnsureAll();

        Assert.Contains("left-half", report.Created);
        Assert.Empty(report.Repaired);
        Assert.Contains(path, _store.Paths);
        Assert.Equal("tiler left-half", _store.GetEntryString(path, "command"));
    }

    [Fact]
    public void EnsureAll_UnlistedPathWithLiveCommand_RelistsItInsteadOfRejecting()
    {
        // The state defect B left behind: the list lost a path, the entry block and its command
        // survived. --install-keybindings exists to repair exactly that, so it must re-list; the
        // dialog's edit is what refuses (SetBinding_StaleListRead_WritesNothingAndRaises).
        var manager = Manager();
        manager.EnsureAll();
        var left = KeybindingManager.PathFor(Position.LeftHalf);
        _store.Paths.Remove(left);
        _store.SetEntryString(left, "binding", "<Super>h");

        var report = manager.EnsureAll();

        Assert.Contains(left, _store.Paths);
        Assert.Contains("left-half", report.Repaired);
        Assert.Empty(report.Created);
        Assert.Equal("<Super>h", _store.GetEntryString(left, "binding"));
    }

    [Fact]
    public void EnsureAll_AfterChannelChange_RepairsEveryCommandAndKeepsBindings()
    {
        Manager().EnsureAll();
        _store.SetEntryString(KeybindingManager.PathFor(Position.Full), "binding", "<Super>f");

        var report = new KeybindingManager(_store, InstallChannel.Flatpak).EnsureAll();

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
        _store.BuiltIns["switch-to-application-1"] = ["<Super><Ctrl>E"];

        var report = Manager().EnsureAll();

        var conflict = Assert.Single(report.SkippedConflicts);
        Assert.Equal(Position.LeftThird, conflict.Position);
        Assert.Equal("<Super><Ctrl>E", conflict.Binding);
        Assert.Equal("switch-to-application-1", conflict.Owner);
        Assert.DoesNotContain(KeybindingManager.PathFor(Position.LeftThird), _store.Paths);
        Assert.DoesNotContain("left-third", report.Created);
    }

    [Fact]
    public void EnsureAll_DefaultTakenByAnotherCustomEntry_IsSkippedAndNamedByItsOwner()
    {
        _store.SetCustomPaths(["/org/gnome/settings-daemon/plugins/custom-keybindings/mine/"]);
        _store.SetEntryString("/org/gnome/settings-daemon/plugins/custom-keybindings/mine/", "name", "open-files");
        _store.SetEntryString("/org/gnome/settings-daemon/plugins/custom-keybindings/mine/", "binding", "<Super><Ctrl>Return");

        var report = Manager().EnsureAll();

        var conflict = Assert.Single(report.SkippedConflicts);
        Assert.Equal(Position.Full, conflict.Position);
        Assert.Equal("open-files", conflict.Owner);
    }

    [Fact]
    public void EnsureAll_StockGNOMEBuiltIns_DontCollideWithTheNewDefaults()
    {
        // The built-ins a stock GNOME 45+ session ships — the keys the old Super-only table
        // collided with. The Super+Ctrl table is chosen to clear all of them.
        _store.BuiltIns["toggle-tiled-left"] = ["<Super>Left"];
        _store.BuiltIns["toggle-tiled-right"] = ["<Super>Right"];
        _store.BuiltIns["switch-to-application-1"] = ["<Super>1"];
        _store.BuiltIns["switch-to-application-3"] = ["<Super>3"];
        _store.BuiltIns["switch-to-workspace-left"] = ["<Super>Page_Up", "<Super><Alt>Left"];
        _store.BuiltIns["switch-to-workspace-right"] = ["<Super>Page_Down", "<Super><Alt>Right"];

        var report = Manager().EnsureAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Created);
        Assert.Empty(report.SkippedConflicts);
    }

    [Fact]
    public void EnsureAll_EmptyBuiltInAccelerator_BlocksNothing()
    {
        // An entry holding the empty accelerator must not make any position look taken.
        _store.BuiltIns["some-key"] = [""];

        var report = Manager().EnsureAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Created);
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
        Assert.Equal("<Super><Ctrl>Left", _store.GetEntryString(path, "binding"));
    }

    [Fact]
    public void SetBinding_OnAPositionEnsureAllSkipped_ListsTheEntryTheUserAskedFor()
    {
        _store.BuiltIns["switch-to-application-1"] = ["<Super><Ctrl>E"];
        var manager = Manager();
        manager.EnsureAll();

        manager.SetBinding(Position.LeftThird, "<Super><Shift>1");

        var path = KeybindingManager.PathFor(Position.LeftThird);
        Assert.Contains(path, _store.Paths);
        Assert.Equal("<Super><Shift>1", _store.GetEntryString(path, "binding"));
        Assert.Equal("tiler left-third", _store.GetEntryString(path, "command"));
    }

    [Fact]
    public void SetBinding_StaleListRead_WritesNothingAndRaises()
    {
        // TL-506's measured corruption: every entry block survived, the list read came back
        // truncated to one path. Appending onto it would commit that truncation.
        var manager = Manager();
        manager.EnsureAll();
        var full = KeybindingManager.PathFor(Position.Full);
        _store.Paths.Clear();
        _store.Paths.Add(full);

        var error = Assert.Throws<KeybindingListUnreadable>(() => manager.SetBinding(Position.LeftHalf, "<Ctrl>B"));

        Assert.Equal(11, _store.SetCustomPathsCalls); // EnsureAll's eleven; the guarded edit added none
        Assert.Contains(KeybindingManager.PathFor(Position.LeftHalf), error.MissingPaths);
        Assert.Equal(10, error.MissingPaths.Count);
        Assert.Equal("could not read your shortcuts; nothing was changed", error.Detail);
        Assert.DoesNotContain(KeybindingManager.PathFor(Position.LeftHalf), _store.Paths);
    }

    [Fact]
    public void SetBinding_AppendKeepsEveryExistingPath()
    {
        var foreign = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom0/";
        var sibling = KeybindingManager.PathFor(Position.Full);
        _store.SetCustomPaths([sibling, foreign]);
        _store.SetEntryString(sibling, "command", "tiler full");

        Manager().SetBinding(Position.LeftHalf, "<Ctrl>B");

        Assert.Equal(2, _store.SetCustomPathsCalls); // the seed write plus exactly one append
        Assert.Equal([sibling, foreign, KeybindingManager.PathFor(Position.LeftHalf)], _store.Paths);
    }

    [Fact]
    public void SetBinding_PostWriteMismatch_RaisesWithoutASecondWrite()
    {
        // Tripwire only: a backend that kept nothing must be reported, never rewritten.
        _store.DropPathsOnWrite = true;

        var error = Assert.Throws<KeybindingListInconsistent>(() => Manager().SetBinding(Position.Full, "<Ctrl>B"));

        Assert.Equal(1, _store.SetCustomPathsCalls);
        Assert.Equal("shortcuts may be inconsistent — run `tiler doctor`", error.Detail);
    }

    [Fact]
    public void SetBinding_MissingSchema_IsANoOp()
    {
        _store.SchemaInstalled = false;

        Assert.Null(Record.Exception(() => Manager().SetBinding(Position.LeftHalf, "<Super><Alt>L")));
        Assert.Empty(_store.Paths);
        Assert.Empty(_store.Entries);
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

    /// <summary>
    /// AC2's 50 ms budget for the second invocation: a warm no-op run must be reads only, so the
    /// tile path can afford to call this every time. Manager logic only — the real dconf cost is a
    /// manual measurement, the end-to-end guard is CI's startup budget.
    /// </summary>
    /// <summary>
    /// The removal side of a channel switch: what the old channel created must still be ours, or the
    /// user is left with shortcuts pointing at a binary the new install does not have.
    /// </summary>
    [Fact]
    public void RemoveAll_FromTheFlatpakChannel_StillRemovesWhatTheSystemChannelCreated()
    {
        Manager().EnsureAll();

        var report = new KeybindingManager(_store, InstallChannel.Flatpak).RemoveAll();

        Assert.Equal(ConfigDefaults.Positions.Select(ConfigDefaults.Token), report.Removed);
        Assert.Empty(_store.Paths);
        Assert.Empty(_store.Entries);
    }

    [Fact]
    public void EnsureAll_SecondRun_NoOpUnderBudget()
    {
        Manager().EnsureAll();
        var samples = new List<double>(20);
        for (var round = 0; round < 20; round++)
        {
            var start = Stopwatch.GetTimestamp();
            var report = Manager().EnsureAll();
            samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);

            Assert.Empty(report.Created);
            Assert.Empty(report.Repaired);
            Assert.Empty(report.SkippedConflicts);
        }

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
        Assert.True(p95 < 50, $"second-run p95 was {p95:F1} ms, budget 50 ms");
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
