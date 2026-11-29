using Tiler.Engine;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.Backends.X11;

/// <summary>
/// The X11 backend from docs/architecture/backends.md: RANDR monitors with `_NET_WORKAREA`
/// clipping, `_NET_LIST_OF_MONITORS` fallback, EWMH focus and frame-extent-aware apply. The
/// wire is synchronous, so the task-returning contract is satisfied with completed tasks.
/// </summary>
internal sealed unsafe class X11Backend : IWindowBackend
{
    private readonly string? _displayName;
    private X11Wire? _wire;

    /// <param name="displayName">`null` → read `$DISPLAY` on first use.</param>
    /// <param name="wire">A display the caller already opened and owns (tests, other displays).</param>
    public X11Backend(string? displayName = null, X11Wire? wire = null)
    {
        _displayName = displayName;
        _wire = wire;
    }

    public string Name => "x11";

    /// <summary>"randr" when XRRGetMonitors answered, "fallback" when the EWMH properties did.</summary>
    public string MonitorSource { get; private set; } = "unknown";

    /// <summary>Server RANDR version, or "none" when the extension is disabled or absent.</summary>
    public string RandRVersion { get; private set; } = "none";

    public Task<IReadOnlyList<Monitor>> GetMonitorsAsync() => Task.FromResult(GetMonitors());

    public Task<FocusResult?> GetFocusedWindowAsync() => Task.FromResult(GetFocusedWindow());

    public Task ApplyRectangleAsync(ulong windowId, TileRect rect)
    {
        ApplyRectangle(windowId, rect);
        return Task.CompletedTask;
    }

    public Task<HealthStatus> CheckAsync() => Task.FromResult(Check());

    // The display lives as long as the process; tests hand in a wire they dispose themselves.
    private X11Wire Wire => _wire ??= X11Wire.Open(Display);

    private string? Display => _displayName ?? Environment.GetEnvironmentVariable("DISPLAY");

    /// <summary>
    /// The three states `tiler doctor` tells apart (TL-203): no `$DISPLAY`, an unreachable
    /// server, and RANDR missing while the EWMH fallback still works.
    /// </summary>
    private HealthStatus Check()
    {
        if (string.IsNullOrEmpty(Display))
        {
            return new HealthStatus(false, "no $DISPLAY");
        }

        try
        {
            Wire.Sync();
        }
        catch (NoDisplay)
        {
            return new HealthStatus(false, $"X server unreachable: DISPLAY is \"{Display}\"");
        }

        GetMonitors();
        return MonitorSource == "randr"
            ? new HealthStatus(true, $"RANDR {RandRVersion}")
            : new HealthStatus(true, "RANDR unavailable, using EWMH fallback");
    }

    public IReadOnlyList<Monitor> GetMonitors()
    {
        if (ReadRandRMonitors() is { Count: > 0 } monitors)
        {
            MonitorSource = "randr";
            return monitors;
        }

        MonitorSource = "fallback";
        return ReadEwmhMonitors();
    }

    /// <summary>null means "no focusable window" (focus on root/None).</summary>
    public FocusResult? GetFocusedWindow()
    {
        var active = Wire.ReadLongs(Wire.Root, Wire.Atom("_NET_ACTIVE_WINDOW"), Wire.Atom("WINDOW"));
        if (active.Length == 0 || active[0] == 0)
        {
            return null;
        }

        var window = (nint)active[0];
        var rect = GetClientRect((ulong)window);
        var monitor = TargetMonitor(GetMonitors(), (ulong)window, rect);
        return new FocusResult((ulong)window, Title(window), monitor, rect.X, rect.Y, rect.Width, rect.Height);
    }

    /// <summary>Client area (the part a tile covers) in screen-absolute coordinates.</summary>
    public TileRect GetClientRect(ulong windowId)
    {
        var window = (nint)windowId;
        var attributes = Wire.Attributes(window);
        var (x, y) = Wire.TranslateToRoot(window);
        return new TileRect(x, y, attributes.Width, attributes.Height);
    }

    /// <summary>
    /// The spec's <c>XGetWindowReparentData</c> is not a libX11 function; this is the same
    /// answer built from XQueryTree + XTranslateCoordinates: the WM frame's origin on root.
    /// </summary>
    public (int X, int Y) GetFrameOrigin(ulong windowId)
    {
        var window = (nint)windowId;
        var parent = Wire.Parent(window);
        return Wire.TranslateToRoot(parent == Wire.Root ? window : parent);
    }

    /// <summary>Frame extents as (left top right bottom); all zero for a CSD window with no frame.</summary>
    public long[] GetFrameExtents(ulong windowId) =>
        Wire.ReadLongs((nint)windowId, Wire.Atom("_NET_FRAME_EXTENTS"), Wire.Atom("CARDINAL"));

    /// <summary>Places the client area exactly at <paramref name="rect"/>; absolute coordinates.</summary>
    public void ApplyRectangle(ulong windowId, TileRect rect)
    {
        if (Wire.Attributes((nint)windowId).OverrideRedirect != 0)
        {
            throw new WindowNotTileable(windowId, "override-redirect: popups, dialogs and docks are not tileable");
        }

        var window = (nint)windowId;
        var extents = GetFrameExtents(windowId);
        if (extents.Length == 4 && (extents[0] | extents[1] | extents[2] | extents[3]) != 0)
        {
            var (left, top, right, bottom) = (extents[0], extents[1], extents[2], extents[3]);
            var frame = Wire.Parent(window);
            Wire.MoveResize(frame,
                rect.X - (int)left, rect.Y - (int)top,
                (uint)(rect.Width + left + right), (uint)(rect.Height + top + bottom));
            // shortcut: no window manager under Xvfb to resize the client after a frame resize;
            // a real WM does this itself, so set the client size explicitly too.
            Wire.MoveResize(window, (int)left, (int)top, (uint)rect.Width, (uint)rect.Height);
            return;
        }

        Wire.MoveResize(window, rect.X, rect.Y, (uint)rect.Width, (uint)rect.Height);
    }

    private List<Monitor>? ReadRandRMonitors()
    {
        RandRVersion = "none";
        // XQueryExtension is the silent probe; XRRQueryVersion warns on stderr when RANDR is out.
        using var extension = new Utf8String("RANDR");
        int opcode;
        int firstEvent;
        int firstError;
        if (X11Native.QueryExtension(Wire.Display, extension.Pointer, &opcode, &firstEvent, &firstError) == 0)
        {
            return null;
        }

        if (XrandrNative.QueryVersion == null || XrandrNative.GetMonitors == null || XrandrNative.FreeMonitors == null)
        {
            return null;
        }

        // RRGetMonitors needs Xrandr >= 1.4.
        int major;
        int minor;
        if (XrandrNative.QueryVersion(Wire.Display, &major, &minor) == 0 || major * 100 + minor < 104)
        {
            return null;
        }

        RandRVersion = $"{major}.{minor}";
        int count;
        var info = XrandrNative.GetMonitors(Wire.Display, Wire.Root, 1, &count);
        if (info is null || count <= 0)
        {
            return null;
        }

        try
        {
            var geometries = new List<(uint Id, string Name, TileRect Geometry)>(count);
            for (var i = 0; i < count; i++)
            {
                var monitor = info[i];
                geometries.Add(((uint)monitor.Name, Wire.AtomName(monitor.Name),
                    new TileRect(monitor.X, monitor.Y, monitor.Width, monitor.Height)));
            }

            return MonitorsFromRandRGeometry(geometries, ReadWorkArea());
        }
        finally
        {
            XrandrNative.FreeMonitors(info);
        }
    }

    /// <summary>
    /// RANDR reports monitor geometry, not an EWMH work area: every monitor's work area is its
    /// own rect clipped to `_NET_WORKAREA` (what GDK does), the full monitor when the property is
    /// absent. Pure, so the per-monitor clipping of a multi-head screen is pinned without a
    /// second RandR monitor — a bare Xvfb rejects `RRSetMonitor` (backends.md).
    /// </summary>
    internal static List<Monitor> MonitorsFromRandRGeometry(
        IReadOnlyList<(uint Id, string Name, TileRect Geometry)> monitors, TileRect? screenWorkArea)
    {
        var result = new List<Monitor>(monitors.Count);
        foreach (var (id, name, geometry) in monitors)
        {
            var work = Intersect(geometry, screenWorkArea) ?? geometry;
            result.Add(new Monitor(id, geometry.X, geometry.Y, geometry.Width, geometry.Height,
                work.X, work.Y, work.Width, work.Height, name));
        }

        return result;
    }

    private List<Monitor> ReadEwmhMonitors()
    {
        var desktopWorkArea = ReadWorkArea();
        var monitors = new List<Monitor>();

        // shortcut: _NET_LIST_OF_MONITORS is a draft EWMH property with no published layout
        // and no producer in a bare Xvfb; read flat CARDINAL rects (x, y, width, height) each.
        var list = Wire.ReadLongs(Wire.Root, Wire.Atom("_NET_LIST_OF_MONITORS"), X11Native.AnyPropertyType);
        for (var i = 0; i + 3 < list.Length; i += 4)
        {
            var geometry = new TileRect((int)list[i], (int)list[i + 1], (int)list[i + 2], (int)list[i + 3]);
            // Documented degradation: _NET_WORKAREA is per screen, so only the first monitor
            // gets it; every other monitor's work area is its full geometry.
            var work = monitors.Count == 0 ? Intersect(geometry, desktopWorkArea) ?? geometry : geometry;
            monitors.Add(new Monitor((uint)monitors.Count, geometry.X, geometry.Y, geometry.Width, geometry.Height,
                work.X, work.Y, work.Width, work.Height, $"monitor{monitors.Count}"));
        }

        if (monitors.Count > 0)
        {
            return monitors;
        }

        var root = Wire.Geometry(Wire.Root);
        var rootWork = Intersect(root, desktopWorkArea) ?? root;
        return [new Monitor(0, root.X, root.Y, root.Width, root.Height, rootWork.X, rootWork.Y, rootWork.Width, rootWork.Height, "root")];
    }

    private TileRect? ReadWorkArea()
    {
        // _NET_WORKAREA holds one rect per desktop; the first is the one in use.
        var values = Wire.ReadLongs(Wire.Root, Wire.Atom("_NET_WORKAREA"), Wire.Atom("CARDINAL"));
        return values.Length >= 4
            ? new TileRect((int)values[0], (int)values[1], (int)values[2], (int)values[3])
            : null;
    }

    private string Title(nint window)
    {
        var utf8 = Wire.ReadBytes(window, Wire.Atom("_NET_WM_NAME"));
        if (utf8.Length > 0)
        {
            return System.Text.Encoding.UTF8.GetString(utf8);
        }

        // WM_NAME is ICCCM compound text/latin-1; good enough for a window title.
        return System.Text.Encoding.Latin1.GetString(Wire.ReadBytes(window, Wire.Atom("WM_NAME")));
    }

    // Rule 1 of docs/features/runtime-geometry.md: the monitor under the window's center; its
    // failure row: the window's top-left corner; nothing contains it -> the state is stale (5).
    private static uint TargetMonitor(IReadOnlyList<Monitor> monitors, ulong windowId, TileRect rect)
    {
        if (ContainingMonitor(monitors, rect.X + rect.Width / 2, rect.Y + rect.Height / 2) is { } byCenter)
        {
            return byCenter;
        }

        if (ContainingMonitor(monitors, rect.X, rect.Y) is { } byCorner)
        {
            return byCorner;
        }

        throw new MonitorStateStale(
            $"window {windowId} at x={rect.X} y={rect.Y} {rect.Width}x{rect.Height} is on none of the {monitors.Count} reported monitor(s)");
    }

    private static uint? ContainingMonitor(IReadOnlyList<Monitor> monitors, int x, int y)
    {
        foreach (var monitor in monitors)
        {
            if (x >= monitor.X && x < monitor.X + monitor.Width &&
                y >= monitor.Y && y < monitor.Y + monitor.Height)
            {
                return monitor.Id;
            }
        }

        return null;
    }

    private static TileRect? Intersect(TileRect a, TileRect? b)
    {
        if (b is not { } other)
        {
            return null;
        }

        var x = Math.Max(a.X, other.X);
        var y = Math.Max(a.Y, other.Y);
        var right = Math.Min(a.X + a.Width, other.X + other.Width);
        var bottom = Math.Min(a.Y + a.Height, other.Y + other.Height);
        return right > x && bottom > y ? new TileRect(x, y, right - x, bottom - y) : null;
    }
}
