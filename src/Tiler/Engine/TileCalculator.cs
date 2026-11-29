namespace Tiler.Engine;

// Grid math from docs/features/window-positions.md ## Math. Pure: no display, no backend.
public static class TileCalculator
{
    public const int MIN_TILE_SIZE = 100;

    public static TileRect Calculate(Monitor monitor, Position position)
    {
        var (cols, colStart, colSpan, rows, rowStart, rowSpan) = Grid(position);

        var cellW = monitor.WorkWidth / cols;
        var cellH = monitor.WorkHeight / rows;
        var x = monitor.WorkX + colStart * cellW;
        var y = monitor.WorkY + rowStart * cellH;

        var width = Width(monitor.WorkX, monitor.WorkWidth, cols, colStart, colSpan, cellW);
        var height = Width(monitor.WorkY, monitor.WorkHeight, rows, rowStart, rowSpan, cellH);

        if (width < MIN_TILE_SIZE || height < MIN_TILE_SIZE)
        {
            throw new MonitorTooSmall(width, height);
        }

        return new TileRect(x, y, width, height);
    }

    // Rule 3 of the spec: re-applying a position is a no-op within 1px. The apply path decides
    // what to do with it; the calculator only answers the question (TL-203/204).
    public static bool IsAtRect(TileRect current, TileRect target) =>
        Math.Abs(current.X - target.X) <= 1 &&
        Math.Abs(current.Y - target.Y) <= 1 &&
        Math.Abs(current.Width - target.Width) <= 1 &&
        Math.Abs(current.Height - target.Height) <= 1;

    // The trailing cell absorbs the leftover pixels, so the last col/row reaches the far edge.
    // The condition is "the span reaches the last cell", not the spec's literal `span == cells`:
    // at 1919/3 the latter leaves a 2px gap.
    private static int Width(int workStart, int workSize, int cells, int cellStart, int cellSpan, int cell) =>
        cellStart + cellSpan == cells
            ? workStart + workSize - (workStart + cellStart * cell)
            : cellSpan * cell;

    private static (int Cols, int ColStart, int ColSpan, int Rows, int RowStart, int RowSpan) Grid(Position position) =>
        position switch
        {
            Position.Full => (1, 0, 1, 1, 0, 1),
            Position.LeftHalf => (2, 0, 1, 1, 0, 1),
            Position.MiddleHalf => (4, 1, 2, 1, 0, 1),
            Position.RightHalf => (2, 1, 1, 1, 0, 1),
            Position.LeftThird => (3, 0, 1, 1, 0, 1),
            Position.MiddleThird => (3, 1, 1, 1, 0, 1),
            Position.RightThird => (3, 2, 1, 1, 0, 1),
            Position.LeftTwoThirds => (3, 0, 2, 1, 0, 1),
            Position.RightTwoThirds => (3, 1, 2, 1, 0, 1),
            Position.LeftQuarter => (4, 0, 1, 1, 0, 1),
            Position.RightQuarter => (4, 3, 1, 1, 0, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
}
