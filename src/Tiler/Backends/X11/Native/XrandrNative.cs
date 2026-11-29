using System.Runtime.InteropServices;

namespace Tiler.Backends.X11;

/// <summary>
/// libXrandr 1.5 entry points, same dlopen + function-pointer approach. The library is optional:
/// a missing libXrandr leaves every pointer null, so a machine without it degrades to the EWMH
/// fallback (docs/architecture/backends.md) instead of failing in a static constructor.
/// </summary>
internal static unsafe class XrandrNative
{
    private static readonly nint Library = Load();

    // Doubles as the "is RANDR there" probe: returns 0 when the extension is disabled.
    public static readonly delegate* unmanaged<nint, int*, int*, int> QueryVersion =
        (delegate* unmanaged<nint, int*, int*, int>)Export("XRRQueryVersion");

    public static readonly delegate* unmanaged<nint, nint, int, int*, XRRMonitorInfo*> GetMonitors =
        (delegate* unmanaged<nint, nint, int, int*, XRRMonitorInfo*>)Export("XRRGetMonitors");

    public static readonly delegate* unmanaged<XRRMonitorInfo*, void> FreeMonitors =
        (delegate* unmanaged<XRRMonitorInfo*, void>)Export("XRRFreeMonitors");

    private static nint Load()
    {
        try
        {
            return NativeLibrary.Load("libXrandr.so.2");
        }
        catch (DllNotFoundException)
        {
            return 0;
        }
    }

    private static void* Export(string name) =>
        Library != 0 && NativeLibrary.TryGetExport(Library, name, out var address) ? (void*)address : null;
}

// XRRMonitorInfo from libXrandr 1.5 (Xrandr.h).
[StructLayout(LayoutKind.Sequential)]
internal struct XRRMonitorInfo
{
    public nint Name;
    public int Primary;
    public int Automatic;
    public int NOutput;
    public int X, Y, Width, Height;
    public int MWidth, MHeight;
    public nint Outputs;
}
