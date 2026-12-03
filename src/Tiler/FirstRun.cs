using Tiler.Config;

namespace Tiler;

/// <summary>
/// docs/features/keybindings.md ## Lifecycle on the tile path: the first invocation creates the 11
/// custom shortcuts, every later one only repairs them. Nothing is printed either way — a missing
/// media-keys schema is doctor's red row, not a failed tile, so the tile never fails here.
/// </summary>
internal static class FirstRun
{
    /// <param name="open">A seam for the tests: production passes <see cref="GirCoreKeybindingStore.Open"/>.</param>
    /// <param name="detect">
    /// A seam for the tests: production passes <see cref="InstallChannels.Detect"/>. Its warning is
    /// doctor's row, never this path's output.
    /// </param>
    internal static void RegisterKeybindings(Func<IKeybindingStore?>? open = null,
        Func<InstallChannelDetection>? detect = null)
    {
        try
        {
            if ((open ?? GirCoreKeybindingStore.Open)() is not { SchemaInstalled: true } store)
            {
                return;
            }

            new KeybindingManager(store, (detect ?? InstallChannels.Detect)().Channel).EnsureAll();
        }
        catch (Exception)
        {
            // A broken dconf must cost the shortcuts, not the tile.
        }
    }
}
