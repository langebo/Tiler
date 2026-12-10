using Gtk;
using Tiler.Engine;

namespace Tiler.Gui;

/// <summary>
/// The dialog's pictograms: the app icon's flat tile-grid mark
/// (packaging/desktop/icons/hicolor/scalable/apps/dev.blange.tiler.svg), drawn in cairo at the size
/// of a row. Two tones of the theme's own foreground, so light and dark follow the theme without a
/// palette; the icon's accent is the only fixed colour. Drawn rather than shipped as an SVG or an
/// icon-theme name: a shipped SVG needs librsvg at runtime, and no theme symbol is in this family.
/// </summary>
internal static class TileIcons
{
    public const int ICON_SIZE = 16;

    // The app icon's accent (#3584e4).
    private const double ACCENT_R = 0x35 / 255.0;
    private const double ACCENT_G = 0x84 / 255.0;
    private const double ACCENT_B = 0xE4 / 255.0;

    // The unlit half of a mark: the same foreground at low alpha, so it dims instead of hardcoding grey.
    private const double QUIET_ALPHA = 0.35;

    // The app icon's proportions (36-wide tiles in an 8 gap on a 128 field) at ICON_SIZE.
    private const double MARGIN = 1;
    private const double GAP = 1;
    private const double RADIUS = 1.5;
    private const double DOT = 9;

    /// <summary>
    /// The share of a monitor a position tiles into, as (x, y, width, height) fractions of the work
    /// area. GTK-free and pure, so the glyphs cannot disagree with the bindings without a test failing.
    /// </summary>
    public static (double X, double Y, double Width, double Height) Placement(Position position) => position switch
    {
        Position.Full => (0, 0, 1, 1),
        Position.LeftHalf => (0, 0, 0.5, 1),
        Position.MiddleHalf => (0.25, 0, 0.5, 1),
        Position.RightHalf => (0.5, 0, 0.5, 1),
        Position.LeftThird => (0, 0, 1.0 / 3, 1),
        Position.MiddleThird => (1.0 / 3, 0, 1.0 / 3, 1),
        Position.RightThird => (2.0 / 3, 0, 1.0 / 3, 1),
        Position.LeftTwoThirds => (0, 0, 2.0 / 3, 1),
        Position.RightTwoThirds => (1.0 / 3, 0, 2.0 / 3, 1),
        Position.LeftQuarter => (0, 0, 0.25, 1),
        Position.RightQuarter => (0.75, 0, 0.25, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, "no placement"),
    };

    /// <summary>A subsystem's mark: which cells of the 2×2 tile grid the row lights up.</summary>
    public static Widget SubsystemIcon(Subsystem subsystem, Align valign) =>
        Icon(valign, (cr, area, width, height) => DrawSubsystem(cr, area, subsystem, width, height));

    /// <summary>A position's mark: the monitor field with the region the binding tiles into accented.</summary>
    public static Widget PositionIcon(Position position, Align valign) =>
        Icon(valign, (cr, area, width, height) => DrawPosition(cr, area, position, width, height));

    /// <summary>
    /// A severity verdict in the family's rounded-square shape, recoloured in place: the 5 s gather
    /// rewrites the mark's colour, never the widget tree.
    /// </summary>
    internal sealed class SeverityDot
    {
        private DoctorSeverity _severity;

        public SeverityDot(DoctorSeverity severity)
        {
            _severity = severity;
            Widget = Icon(Align.Start, (cr, _, width, height) => DrawDot(cr, _severity, width, height));
        }

        public Widget Widget { get; }

        public void SetSeverity(DoctorSeverity severity)
        {
            if (_severity == severity)
            {
                return;
            }

            _severity = severity;
            Widget.QueueDraw();
        }
    }

    private static Widget Icon(Align valign, Action<Cairo.Context, DrawingArea, int, int> draw)
    {
        var area = DrawingArea.New();
        area.SetContentWidth(ICON_SIZE);
        area.SetContentHeight(ICON_SIZE);
        area.SetValign(valign);
        area.SetDrawFunc((drawing, cr, width, height) => draw(cr, drawing, width, height));
        return area;
    }

    private static void DrawSubsystem(Cairo.Context cr, DrawingArea area, Subsystem subsystem, int width, int height)
    {
        var fg = Foreground(area);
        var cells = Cells(subsystem);
        var (field, tile) = Grid(width, height);
        // Both halves of the grid, so the mark reads as the same 2×2 family whichever cell is lit.
        Tiles(cr, field, tile, fg, QUIET_ALPHA, cells, lit: false);
        Tiles(cr, field, tile, fg, 1, cells, lit: true);
    }

    private static void DrawPosition(Cairo.Context cr, DrawingArea area, Position position, int width, int height)
    {
        var fg = Foreground(area);
        var field = Math.Min(width, height);
        var x = (width - field) / 2.0;
        var y = (height - field) / 2.0;

        cr.NewPath();
        RoundedSquare(cr, x, y, field, field, RADIUS * 2);
        cr.SetSourceRgba(fg.R, fg.G, fg.B, QUIET_ALPHA);
        cr.Fill();

        var placement = Placement(position);
        cr.NewPath();
        // Inset by half a gap so a region never bleeds into its neighbour at a shared edge.
        RoundedSquare(cr, x + placement.X * field + GAP / 2, y + placement.Y * field + GAP / 2,
            placement.Width * field - GAP, placement.Height * field - GAP, RADIUS);
        cr.SetSourceRgb(ACCENT_R, ACCENT_G, ACCENT_B);
        cr.Fill();
    }

    private static void DrawDot(Cairo.Context cr, DoctorSeverity severity, int width, int height)
    {
        var size = Math.Min(Math.Min(width, height), DOT);
        cr.NewPath();
        RoundedSquare(cr, (width - size) / 2.0, (height - size) / 2.0, size, size, size / 3);
        var (r, g, b) = Palette(severity);
        cr.SetSourceRgb(r, g, b);
        cr.Fill();
    }

    private static void Tiles(Cairo.Context cr, double origin, double tile, (double R, double G, double B) tone,
        double alpha, bool[] cells, bool lit)
    {
        cr.NewPath();
        var any = false;
        for (var cell = 0; cell < cells.Length; cell++)
        {
            if (cells[cell] != lit)
            {
                continue;
            }

            RoundedSquare(cr, origin + (cell % 2) * (tile + GAP), origin + (cell / 2) * (tile + GAP), tile, tile,
                RADIUS);
            any = true;
        }

        if (!any)
        {
            return;
        }

        cr.SetSourceRgba(tone.R, tone.G, tone.B, alpha);
        cr.Fill();
    }

    // Top-left, top-right, bottom-left, bottom-right.
    private static bool[] Cells(Subsystem subsystem) => subsystem switch
    {
        // The whole field: the desktop this process is talking to.
        Subsystem.Session => [true, true, true, true],
        // The right-hand panes: where the backend puts a window.
        Subsystem.Backend => [false, true, false, true],
        // The app icon's own mark: the helper is this product running inside the shell.
        Subsystem.Helper => [false, false, false, true],
        // The stored column: the settings and bindings the dialog reads.
        _ => [true, false, true, false],
    };

    private static (double Origin, double Tile) Grid(int width, int height)
    {
        var size = Math.Min(width, height);
        return ((width - size) / 2.0 + MARGIN, (size - 2 * MARGIN - GAP) / 2);
    }

    private static void RoundedSquare(Cairo.Context cr, double x, double y, double width, double height,
        double radius)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var r = Math.Max(0, Math.Min(radius, Math.Min(width, height) / 2));
        cr.NewSubPath();
        cr.Arc(x + width - r, y + r, r, -Math.PI / 2, 0);
        cr.Arc(x + width - r, y + height - r, r, 0, Math.PI / 2);
        cr.Arc(x + r, y + height - r, r, Math.PI / 2, Math.PI);
        cr.Arc(x + r, y + r, r, Math.PI, 3 * Math.PI / 2);
        cr.ClosePath();
    }

    private static (double R, double G, double B) Foreground(DrawingArea area)
    {
        area.GetColor(out var color);
        using (color)
        {
            return (color.Red, color.Green, color.Blue);
        }
    }

    // The GNOME palette the dialog already used: a verdict reads the same green/amber/red as the shell.
    private static (double R, double G, double B) Palette(DoctorSeverity severity) => severity switch
    {
        DoctorSeverity.Green => (0x33 / 255.0, 0xd1 / 255.0, 0x7a / 255.0),
        DoctorSeverity.Amber => (0xf8 / 255.0, 0xe4 / 255.0, 0x5c / 255.0),
        _ => (0xe0 / 255.0, 0x1b / 255.0, 0x24 / 255.0),
    };
}
