using System.Runtime.InteropServices;

namespace Tiler.Backends.X11;

/// <summary>
/// libX11 entry points resolved with NativeLibrary (= dlopen) into unmanaged function
/// pointers: no DllImport stub, so Native AOT has nothing to marshal and nothing to JIT.
/// </summary>
internal static unsafe class X11Native
{
    public const int Success = 0;
    public const int AnyPropertyType = 0; // None == AnyPropertyType for XGetWindowProperty
    public const int PropModeReplace = 0;
    public const nuint CWOverrideRedirect = 1 << 9;

    private static readonly nint Library = NativeLibrary.Load("libX11.so.6");

    private static void* Export(string name) => (void*)NativeLibrary.GetExport(Library, name);

    // Set by RecordError, read by X11Wire to say which protocol error the failed call hit.
    private static volatile int _lastErrorCode;

    /// <summary>
    /// The X protocol error code of the last failed request (0 when there was none). libX11's
    /// default handler prints "X Error of failed request" and calls exit(1), which would kill the
    /// CLI before the typed errors can render (exit 1 is parser-only, cli.md); this one records
    /// the code and lets Xlib return the failure status the wire turns into WindowNotTileable.
    /// </summary>
    public static int LastErrorCode => _lastErrorCode;

    /// <summary>Drops the recorded code so the next request's outcome can be attributed to it.</summary>
    public static void ClearError() => _lastErrorCode = 0;

    public static readonly delegate* unmanaged<byte*, nint> OpenDisplay = (delegate* unmanaged<byte*, nint>)Export("XOpenDisplay");
    public static readonly delegate* unmanaged<nint, int> CloseDisplay = (delegate* unmanaged<nint, int>)Export("XCloseDisplay");
    public static readonly delegate* unmanaged<nint, nint> DefaultRootWindow = (delegate* unmanaged<nint, nint>)Export("XDefaultRootWindow");
    public static readonly delegate* unmanaged<nint, byte*, int, nint> InternAtom = (delegate* unmanaged<nint, byte*, int, nint>)Export("XInternAtom");
    public static readonly delegate* unmanaged<nint, nint, byte*> GetAtomName = (delegate* unmanaged<nint, nint, byte*>)Export("XGetAtomName");

    public static readonly delegate* unmanaged<nint, nint, nint, nint, nint, int, nint,
        nint*, int*, nuint*, nuint*, byte**, int> GetWindowProperty =
        (delegate* unmanaged<nint, nint, nint, nint, nint, int, nint, nint*, int*, nuint*, nuint*, byte**, int>)Export("XGetWindowProperty");

    public static readonly delegate* unmanaged<nint, nint, nint, nint, int, int, byte*, int, int> ChangeProperty =
        (delegate* unmanaged<nint, nint, nint, nint, int, int, byte*, int, int>)Export("XChangeProperty");

    public static readonly delegate* unmanaged<nint, nint, nint, int> DeleteProperty =
        (delegate* unmanaged<nint, nint, nint, int>)Export("XDeleteProperty");

    public static readonly delegate* unmanaged<nint, byte*, int*, int*, int*, int> QueryExtension =
        (delegate* unmanaged<nint, byte*, int*, int*, int*, int>)Export("XQueryExtension");

    public static readonly delegate* unmanaged<nint, nint, XWindowAttributes*, int> GetWindowAttributes =
        (delegate* unmanaged<nint, nint, XWindowAttributes*, int>)Export("XGetWindowAttributes");

    public static readonly delegate* unmanaged<nint, nint, nint*, nint*, nint**, uint*, int> QueryTree =
        (delegate* unmanaged<nint, nint, nint*, nint*, nint**, uint*, int>)Export("XQueryTree");

    public static readonly delegate* unmanaged<nint, nint, nint, int, int, int*, int*, nint*, int> TranslateCoordinates =
        (delegate* unmanaged<nint, nint, nint, int, int, int*, int*, nint*, int>)Export("XTranslateCoordinates");

    public static readonly delegate* unmanaged<nint, nint, nint*, int*, int*, uint*, uint*, uint*, uint*, int> GetGeometry =
        (delegate* unmanaged<nint, nint, nint*, int*, int*, uint*, uint*, uint*, uint*, int>)Export("XGetGeometry");

    public static readonly delegate* unmanaged<nint, nint, int, int, uint, uint, int> MoveResizeWindow =
        (delegate* unmanaged<nint, nint, int, int, uint, uint, int>)Export("XMoveResizeWindow");

    public static readonly delegate* unmanaged<nint, int, int> Sync = (delegate* unmanaged<nint, int, int>)Export("XSync");
    public static readonly delegate* unmanaged<void*, int> Free = (delegate* unmanaged<void*, int>)Export("XFree");

    public static readonly delegate* unmanaged<nint, nint, int, int, uint, uint, uint, nuint, nuint, nint> CreateSimpleWindow =
        (delegate* unmanaged<nint, nint, int, int, uint, uint, uint, nuint, nuint, nint>)Export("XCreateSimpleWindow");

    public static readonly delegate* unmanaged<nint, nint, int> MapWindow = (delegate* unmanaged<nint, nint, int>)Export("XMapWindow");
    public static readonly delegate* unmanaged<nint, nint, int> DestroyWindow = (delegate* unmanaged<nint, nint, int>)Export("XDestroyWindow");
    public static readonly delegate* unmanaged<nint, nint, nint, int, int, int> ReparentWindow =
        (delegate* unmanaged<nint, nint, nint, int, int, int>)Export("XReparentWindow");

    public static readonly delegate* unmanaged<nint, nint, nuint, XSetWindowAttributes*, int> ChangeWindowAttributes =
        (delegate* unmanaged<nint, nint, nuint, XSetWindowAttributes*, int>)Export("XChangeWindowAttributes");

    public static readonly delegate* unmanaged<nint, nint> SetErrorHandler = (delegate* unmanaged<nint, nint>)Export("XSetErrorHandler");

    // Installed before the first request: field initializers above have already resolved the
    // export, so the handler is in place by the time anything can fail.
    static X11Native() => SetErrorHandler((nint)(delegate* unmanaged<nint, nint, int>)&RecordError);

    // XErrorEvent layout on LP64: type (0), display (8), resourceid (16), serial (24),
    // error_code at byte 32. Returning 0 says "handled", so the call itself reports the failure.
    [UnmanagedCallersOnly]
    private static int RecordError(nint display, nint errorEvent)
    {
        _lastErrorCode = *(byte*)(errorEvent + 32);
        return 0;
    }
}

// Must match Xlib's XWindowAttributes on LP64: offsets are asserted by the xwininfo cross-check
// in the tests (Width/Height/BorderWidth/OverrideRedirect read correctly).
[StructLayout(LayoutKind.Sequential)]
internal struct XWindowAttributes
{
    public int X, Y;
    public int Width, Height;
    public int BorderWidth;
    public int Depth;
    public nint Visual;
    public nint Root;
    public int Class;
    public int BitGravity, WinGravity, BackingStore;
    public nuint BackingPlanes, BackingPixel;
    public int SaveUnder;
    public nint Colormap;
    public int MapInstalled, MapState;
    public nint AllEventMasks, YourEventMask, DoNotPropagateMask;
    public int OverrideRedirect;
    public nint Screen;
}

// Must match Xlib's XSetWindowAttributes on LP64; only OverrideRedirect is used.
[StructLayout(LayoutKind.Sequential)]
internal struct XSetWindowAttributes
{
    public nint BackgroundPixmap;
    public nuint BackgroundPixel;
    public nint BorderPixmap;
    public nuint BorderPixel;
    public int BitGravity, WinGravity, BackingStore;
    public nuint BackingPlanes, BackingPixel;
    public int SaveUnder;
    public nint EventMask, DoNotPropagateMask;
    public int OverrideRedirect;
    public nint Colormap, Cursor;
}
