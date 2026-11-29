using System.Runtime.InteropServices;
using System.Text;
using Tiler.Engine;

namespace Tiler.Backends.X11;

/// <summary>
/// One open X display plus the thin property/geometry helpers the backend and the EWMH
/// test fixture share. Everything is synchronous: a single-shot CLI has nothing to overlap
/// and Xlib is blocking anyway.
/// </summary>
internal sealed unsafe class X11Wire : IDisposable
{
    private readonly Dictionary<string, nint> _atoms = [];

    private X11Wire(nint display, nint root, string displayName)
    {
        Display = display;
        Root = root;
        DisplayName = displayName;
    }

    public nint Display { get; }

    public nint Root { get; }

    public string DisplayName { get; }

    public static X11Wire Open(string? displayName = null)
    {
        nint display;
        if (displayName is null)
        {
            display = X11Native.OpenDisplay(null);
        }
        else
        {
            var name = Marshal.StringToCoTaskMemUTF8(displayName);
            try
            {
                display = X11Native.OpenDisplay((byte*)name);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
            }
        }

        if (display == 0)
        {
            throw new NoDisplay(displayName ?? Environment.GetEnvironmentVariable("DISPLAY"));
        }

        return new X11Wire(display, X11Native.DefaultRootWindow(display), displayName ?? Environment.GetEnvironmentVariable("DISPLAY") ?? "");
    }

    public void Dispose() => X11Native.CloseDisplay(Display);

    public void Sync() => X11Native.Sync(Display, 0);

    public nint Atom(string name)
    {
        if (_atoms.TryGetValue(name, out var atom))
        {
            return atom;
        }

        using var encoded = new Utf8String(name);
        atom = X11Native.InternAtom(Display, encoded.Pointer, 0);
        _atoms[name] = atom;
        return atom;
    }

    public string AtomName(nint atom)
    {
        var name = X11Native.GetAtomName(Display, atom);
        if (name is null)
        {
            return "";
        }

        try
        {
            return Marshal.PtrToStringUTF8((nint)name) ?? "";
        }
        finally
        {
            X11Native.Free(name);
        }
    }

    /// <summary>Reads a format-32 property as the longs Xlib hands back on LP64.</summary>
    public long[] ReadLongs(nint window, nint property, nint requiredType)
    {
        nint actualType;
        int format;
        nuint count;
        nuint bytesAfter;
        byte* data;
        if (X11Native.GetWindowProperty(Display, window, property, 0, 1024, 0, requiredType,
                &actualType, &format, &count, &bytesAfter, &data) != X11Native.Success || data is null)
        {
            return [];
        }

        try
        {
            if (format != 32)
            {
                return [];
            }

            var values = new long[count];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = BitConverter.ToInt64(new ReadOnlySpan<byte>(data + i * sizeof(long), sizeof(long)));
            }

            return values;
        }
        finally
        {
            X11Native.Free(data);
        }
    }

    public byte[] ReadBytes(nint window, nint property)
    {
        nint actualType;
        int format;
        nuint count;
        nuint bytesAfter;
        byte* data;
        if (X11Native.GetWindowProperty(Display, window, property, 0, 1024, 0, X11Native.AnyPropertyType,
                &actualType, &format, &count, &bytesAfter, &data) != X11Native.Success || data is null)
        {
            return [];
        }

        try
        {
            return format == 8 ? new ReadOnlySpan<byte>(data, (int)count).ToArray() : [];
        }
        finally
        {
            X11Native.Free(data);
        }
    }

    public void SetCardinals(nint window, string property, string type, params long[] values)
    {
        fixed (long* data = values)
        {
            X11Native.ChangeProperty(Display, window, Atom(property), Atom(type), 32, X11Native.PropModeReplace, (byte*)data, values.Length);
        }

        Sync();
    }

    public void SetUtf8String(nint window, string property, string value)
    {
        fixed (byte* data = Encoding.UTF8.GetBytes(value))
        {
            X11Native.ChangeProperty(Display, window, Atom(property), Atom("UTF8_STRING"), 8, X11Native.PropModeReplace, data, value.Length);
        }

        Sync();
    }

    public void DeleteProperty(nint window, string property)
    {
        X11Native.DeleteProperty(Display, window, Atom(property));
        Sync();
    }

    public XWindowAttributes Attributes(nint window)
    {
        XWindowAttributes attributes;
        if (X11Native.GetWindowAttributes(Display, window, &attributes) == 0)
        {
            throw Gone(window, "XGetWindowAttributes");
        }

        return attributes;
    }

    public nint Parent(nint window)
    {
        nint root;
        nint parent;
        nint* children;
        uint count;
        if (X11Native.QueryTree(Display, window, &root, &parent, &children, &count) == 0)
        {
            throw Gone(window, "XQueryTree");
        }

        if (children != null)
        {
            X11Native.Free(children);
        }

        return parent;
    }

    /// <summary>(0,0) of the window's inside area in root coordinates; border width is accounted for by the server.</summary>
    public (int X, int Y) TranslateToRoot(nint window)
    {
        int x;
        int y;
        nint child;
        if (X11Native.TranslateCoordinates(Display, window, Root, 0, 0, &x, &y, &child) == 0)
        {
            throw Gone(window, "XTranslateCoordinates");
        }

        return (x, y);
    }

    public TileRect Geometry(nint window)
    {
        nint root;
        int x;
        int y;
        uint width;
        uint height;
        uint borderWidth;
        uint depth;
        if (X11Native.GetGeometry(Display, window, &root, &x, &y, &width, &height, &borderWidth, &depth) == 0)
        {
            throw Gone(window, "XGetGeometry");
        }

        var origin = window == Root ? (X: 0, Y: 0) : TranslateToRoot(window);
        return new TileRect(origin.X, origin.Y, (int)width, (int)height);
    }

    public void MoveResize(nint window, int x, int y, uint width, uint height)
    {
        X11Native.ClearError();
        X11Native.MoveResizeWindow(Display, window, x, y, width, height);
        Sync();
        // A move has no reply, so the server reports a failure on the next sync: without this
        // check a window that died between the attribute read and the move would exit 0.
        if (X11Native.LastErrorCode != 0)
        {
            throw Gone(window, "XMoveResizeWindow");
        }
    }

    // Xlib returns 0 only after an error reached the handler, so the recorded code belongs to
    // this call; an empty code means the failure was not a protocol error.
    private static WindowNotTileable Gone(nint window, string call) =>
        new((ulong)window, X11Native.LastErrorCode == 0
            ? $"window is gone ({call} failed)"
            : $"window is gone ({call} failed, X error {X11Native.LastErrorCode})");
}

/// <summary>Unmanaged null-terminated UTF-8 bytes for the char* Xlib arguments.</summary>
internal readonly unsafe struct Utf8String : IDisposable
{
    private readonly nint _bytes;

    public Utf8String(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + "\0");
        _bytes = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, _bytes, bytes.Length);
    }

    public byte* Pointer => (byte*)_bytes;

    public void Dispose() => Marshal.FreeHGlobal(_bytes);
}
