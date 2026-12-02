using Tiler.Config;
using Tiler.Engine;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// `tiler doctor --install-keybindings` / `--remove-keybindings`: fixed output lines, exit 0 for a
/// clean install even when a default was skipped (conflicts are information), exit 7 when the
/// GNOME shortcut schemas are missing.
/// </summary>
public sealed class KeybindingCommandTests
{
    private readonly FakeKeybindingStore _store = new();

    [Fact]
    public void Install_OnAFirstRun_ReportsTheCreatedCountAndExitsZero()
    {
        var (exitCode, output, error) = Run(remove: false);

        Assert.Equal(0, exitCode);
        Assert.Equal($"created {ConfigDefaults.Positions.Count}{Environment.NewLine}repaired 0{Environment.NewLine}",
            output);
        Assert.Equal("", error);
    }

    [Fact]
    public void Install_WithAConflictingDefault_ReportsTheSkipAndStillExitsZero()
    {
        _store.BuiltIns["switch-to-application-1"] = ["<Super><Ctrl>E"];

        var (exitCode, output, _) = Run(remove: false);

        Assert.Equal(0, exitCode);
        Assert.Equal($"created {ConfigDefaults.Positions.Count - 1}{Environment.NewLine}repaired 0{Environment.NewLine}"
            + $"skipped left-third <Super><Ctrl>E — in use by switch-to-application-1{Environment.NewLine}", output);
    }

    [Fact]
    public void Install_WhenAlreadyInstalled_ReportsNoWork()
    {
        new KeybindingManager(_store).EnsureAll();

        var (exitCode, output, _) = Run(remove: false);

        Assert.Equal(0, exitCode);
        Assert.Equal($"created 0{Environment.NewLine}repaired 0{Environment.NewLine}", output);
    }

    [Fact]
    public void Install_AfterAUserEditedBinding_RepairsOnlyTheCommand()
    {
        new KeybindingManager(_store).EnsureAll();
        var path = KeybindingManager.PathFor(Position.Full);
        _store.SetEntryString(path, "binding", "<Super>f");
        _store.SetEntryString(path, "command", "tiler full --stale");

        var (exitCode, output, _) = Run(remove: false);

        Assert.Equal(0, exitCode);
        Assert.Equal($"created 0{Environment.NewLine}repaired 1{Environment.NewLine}", output);
        Assert.Equal("<Super>f", _store.GetEntryString(path, "binding"));
    }

    [Fact]
    public void Remove_AfterAnInstall_RemovesWhatTheInstallCreated()
    {
        new KeybindingManager(_store).EnsureAll();

        var (exitCode, output, _) = Run(remove: true);

        Assert.Equal(0, exitCode);
        Assert.Equal($"removed {ConfigDefaults.Positions.Count}{Environment.NewLine}", output);
        Assert.Empty(_store.Paths);
        Assert.Empty(_store.Entries);
    }

    [Fact]
    public void MissingSchema_NamesTheRemediationOnStderrAndExitsSeven()
    {
        _store.SchemaInstalled = false;

        var (exitCode, output, error) = Run(remove: false);

        Assert.Equal(7, exitCode);
        Assert.Equal("", output);
        Assert.Equal(KeybindingCommand.SCHEMA_MISSING + Environment.NewLine, error);
    }

    private (int ExitCode, string Output, string Error) Run(bool remove)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = KeybindingCommand.Run(_store, remove, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}
