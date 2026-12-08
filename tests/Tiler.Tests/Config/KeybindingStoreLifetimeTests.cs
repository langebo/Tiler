using Tiler.Config;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// TL-506 defect A, measured in the first matrix run: the dialog's 5 s Status gather opened a fresh
/// store per tick, and the dropped store's <c>GSettings</c> wrappers were collected while native code
/// still held their signal connections — 289 gircore "obsolete dotnet instance" warnings in a single
/// GC batch. What is pinned here is the fix's contract: one store per process, still readable after a
/// forced collection. The warning itself needs dconf change notifications, which a plain
/// <c>dotnet test</c> has no isolated db for (no private bus on this host); the isolated matrix run
/// greps the product's stderr for it instead.
/// </summary>
public sealed class KeybindingStoreLifetimeTests
{
    [Fact]
    public void KeybindingStore_Open_ReturnsTheProcessWideStore()
    {
        Assert.Same(GirCoreKeybindingStore.Open(), GirCoreKeybindingStore.Open());
    }

    /// <summary>
    /// Reads only: with the media-keys schemas present this touches the developer's own dconf for
    /// reads, which is what every <c>tiler doctor</c> here does too. Without them there is nothing
    /// to read and the store reports so (<c>SchemaInstalled</c> is doctor's red row).
    /// </summary>
    [Fact]
    public void KeybindingStore_WrappersSurviveForcedGC()
    {
        var store = GirCoreKeybindingStore.Open();
        Assert.Same(store, GirCoreKeybindingStore.Open());
        if (!store.SchemaInstalled)
        {
            return;
        }

        var paths = store.GetCustomPaths();
        var builtIns = store.BuiltInBindings();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(paths, store.GetCustomPaths());
        Assert.Equal(builtIns, store.BuiltInBindings());
    }
}
