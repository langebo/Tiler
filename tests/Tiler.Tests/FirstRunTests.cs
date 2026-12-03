using Tiler.Config;
using Tiler.Engine;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// The tile path's registration half (docs/features/keybindings.md ## Lifecycle): one invocation
/// creates what is missing, and nothing here may ever fail the tile — a broken store costs the
/// shortcuts, and doctor is the place that reports it.
/// </summary>
public sealed class FirstRunTests
{
    [Fact]
    public void RegisterKeybindings_FirstRun_CreatesEveryPosition()
    {
        var store = new FakeKeybindingStore();

        FirstRun.RegisterKeybindings(() => store);

        Assert.Equal(ConfigDefaults.Positions.Select(KeybindingManager.PathFor), store.Paths);
        foreach (var position in ConfigDefaults.Positions)
        {
            var path = KeybindingManager.PathFor(position);
            Assert.Equal(ConfigDefaults.Keybindings[position], store.GetEntryString(path, "binding"));
            Assert.Equal($"tiler {ConfigDefaults.Token(position)}", store.GetEntryString(path, "command"));
        }
    }

    [Fact]
    public void RegisterKeybindings_InTheFlatpak_WritesTheFlatpakCommand()
    {
        var store = new FakeKeybindingStore();

        FirstRun.RegisterKeybindings(() => store,
            () => new InstallChannelDetection(InstallChannel.Flatpak));

        Assert.Equal("flatpak run dev.blange.tiler full",
            store.GetEntryString(KeybindingManager.PathFor(Position.Full), "command"));
    }

    [Fact]
    public void RegisterKeybindings_OpensTheStoreOncePerInvocation()
    {
        var opens = 0;

        FirstRun.RegisterKeybindings(() =>
        {
            opens++;
            return new FakeKeybindingStore();
        });

        Assert.Equal(1, opens);
    }

    [Fact]
    public void RegisterKeybindings_NoSchemas_IsASilentNoOp()
    {
        Assert.Null(Record.Exception(() => FirstRun.RegisterKeybindings(() => null)));
        var store = new FakeKeybindingStore { SchemaInstalled = false };
        FirstRun.RegisterKeybindings(() => store);

        Assert.Empty(store.Paths);
    }

    [Fact]
    public void RegisterKeybindings_BrokenStore_IsSwallowed()
    {
        var store = new FakeKeybindingStore { Failure = new InvalidOperationException("dconf is unreadable") };

        Assert.Null(Record.Exception(() => FirstRun.RegisterKeybindings(() => store)));
        Assert.Null(Record.Exception(() => FirstRun.RegisterKeybindings(
            () => throw new InvalidOperationException("GLib cannot open the schemas"))));
    }
}
