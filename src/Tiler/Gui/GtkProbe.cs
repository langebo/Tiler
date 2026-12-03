using System.Runtime.InteropServices;

namespace Tiler.Gui;

/// <summary>
/// The check `tiler gui` makes before reaching any GTK type: without the shared library installed,
/// the first such touch aborts the process (`DllNotFoundException`, exit 134 — measured, see
/// docs/features/settings-dialog.md § M0 spike result), which is not a message the user can act on.
/// Only <see cref="NativeLibrary"/> is used here, so this file is safe to reach without GTK.
/// </summary>
internal static class GtkProbe
{
    internal const string GTK_LIBRARY = "libgtk-4.so.1";

    /// <summary>Never throws: a library the loader cannot find reads as unavailable.</summary>
    internal static bool IsAvailable(string library) => NativeLibrary.TryLoad(library, out _);
}
