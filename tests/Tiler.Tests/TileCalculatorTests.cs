using Tiler.Engine;
using Xunit;
using Monitor = Tiler.Engine.Monitor;

namespace Tiler.Tests;

public class TileCalculatorTests
{
    private static readonly Position[] AllPositions = Enum.GetValues<Position>();

    [Theory]
    [InlineData(Position.Full)]
    [InlineData(Position.LeftHalf)]
    [InlineData(Position.MiddleHalf)]
    [InlineData(Position.RightHalf)]
    [InlineData(Position.LeftThird)]
    [InlineData(Position.MiddleThird)]
    [InlineData(Position.RightThird)]
    [InlineData(Position.LeftTwoThirds)]
    [InlineData(Position.RightTwoThirds)]
    [InlineData(Position.LeftQuarter)]
    [InlineData(Position.RightQuarter)]
    public void Calculate_MatchesLegacyCalculatePosition_AllPositions_3840x1568(Position position)
    {
        // The 32px menu bar and the 3840-wide visible area the old path hardcodes.
        var monitor = MonitorWith(0, 3840, workY: 32, workHeight: 1568);

        var legacy = Repositioner.CalculatePosition(position);
        var tile = TileCalculator.Calculate(monitor, position);

        Assert.Equal(legacy.X, tile.X);
        Assert.Equal((int)legacy.Width, tile.Width);
        Assert.Equal(32, tile.Y);
        Assert.Equal(1568, tile.Height);
    }

    [Fact]
    public void Calculate_TileAlwaysFitsWorkArea_RandomMonitors()
    {
        var random = new Random(202);

        foreach (var monitor in RandomMonitors(random, 200))
        {
            foreach (var position in AllPositions)
            {
                var tile = TileCalculator.Calculate(monitor, position);

                Assert.True(tile.X >= monitor.WorkX, $"{position} left {tile.X} < {monitor.WorkX}");
                Assert.True(tile.Y >= monitor.WorkY, $"{position} top {tile.Y} < {monitor.WorkY}");
                Assert.True(tile.X + tile.Width <= monitor.WorkX + monitor.WorkWidth,
                            $"{position} right edge {tile.X + tile.Width} > {monitor.WorkX + monitor.WorkWidth}");
                Assert.True(tile.Y + tile.Height <= monitor.WorkY + monitor.WorkHeight,
                            $"{position} bottom edge {tile.Y + tile.Height} > {monitor.WorkY + monitor.WorkHeight}");
                Assert.Equal(tile, TileCalculator.Calculate(monitor, position));  // idempotent math
            }
        }
    }

    [Fact]
    public void Calculate_ColumnsTileWorkAreaExactly_Cols2_3_4()
    {
        var widths = new List<int> { 1919, 1920, 1921 };
        var random = new Random(202);
        for (var i = 0; i < 37; i++)
        {
            widths.Add(random.Next(800, 6001));
        }

        foreach (var workX in new[] { 0, 2560 })
        {
            foreach (var workWidth in widths)
            {
                var monitor = MonitorWith(workX, workWidth);

                AssertTilesExactly(monitor, Position.LeftHalf, Position.RightHalf);
                AssertTilesExactly(monitor, Position.LeftThird, Position.MiddleThird, Position.RightThird);
                AssertTilesExactly(monitor, Position.LeftTwoThirds, Position.RightThird);

                // No middle-quarter position exists, so the outer quarters are checked directly.
                var left = TileCalculator.Calculate(monitor, Position.LeftQuarter);
                var right = TileCalculator.Calculate(monitor, Position.RightQuarter);
                Assert.Equal(workX, left.X);
                Assert.Equal(workX + workWidth, right.X + right.Width);
                Assert.True(right.X >= left.X + left.Width, $"quarters overlap at {workWidth}");
                Assert.InRange(right.Width - left.Width, 0, 3);  // one cell plus the remainder
            }
        }
    }

    [Fact]
    public void Calculate_Thirds_1919And1921_NoGapsNoOverflow()
    {
        var at1919 = Thirds(1919);
        Assert.Equal(new[] { 639, 639, 641 }, at1919.Select(t => t.Width));
        Assert.Equal(new[] { 0, 639, 1278 }, at1919.Select(t => t.X));
        Assert.Equal(1919, at1919[^1].X + at1919[^1].Width);

        var at1921 = Thirds(1921);
        Assert.Equal(new[] { 640, 640, 641 }, at1921.Select(t => t.Width));
        Assert.Equal(new[] { 0, 640, 1280 }, at1921.Select(t => t.X));
        Assert.Equal(1921, at1921[^1].X + at1921[^1].Width);
    }

    [Fact]
    public void Calculate_FullOnMonitorWith250pxInset_ThrowsMonitorTooSmall()
    {
        // 300px-tall monitor with a 250px inset leaves a 50px work area.
        var monitor = MonitorWith(0, 3840, workY: 250, workHeight: 50, height: 300);

        var error = Assert.Throws<MonitorTooSmall>(() => TileCalculator.Calculate(monitor, Position.Full));

        Assert.Equal(4, error.ExitCode);
        Assert.Equal("monitor too small for this position", error.Headline);
        Assert.Equal(50, error.ComputedHeight);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(100)]
    public void Calculate_MinSizeGuardBoundary(int workHeight)
    {
        var monitor = MonitorWith(0, 3840, workHeight: workHeight);

        if (workHeight < TileCalculator.MIN_TILE_SIZE)
        {
            Assert.Throws<MonitorTooSmall>(() => TileCalculator.Calculate(monitor, Position.Full));
        }
        else
        {
            Assert.Equal(100, TileCalculator.Calculate(monitor, Position.Full).Height);
        }
    }

    [Fact]
    public void IsAtRect_WithinOnePixel()
    {
        var target = new TileRect(0, 32, 1920, 1568);

        Assert.True(TileCalculator.IsAtRect(target, target));
        Assert.True(TileCalculator.IsAtRect(new TileRect(1, 31, 1921, 1567), target));
        Assert.False(TileCalculator.IsAtRect(new TileRect(2, 32, 1920, 1568), target));
        Assert.False(TileCalculator.IsAtRect(new TileRect(0, 32, 1920, 1570), target));
    }

    private static void AssertTilesExactly(Monitor monitor, params Position[] columns)
    {
        var tiles = columns.Select(p => TileCalculator.Calculate(monitor, p)).ToArray();

        Assert.Equal(monitor.WorkX, tiles[0].X);
        for (var i = 1; i < tiles.Length; i++)
        {
            Assert.Equal(tiles[i - 1].X + tiles[i - 1].Width, tiles[i].X);
        }

        Assert.Equal(monitor.WorkX + monitor.WorkWidth, tiles[^1].X + tiles[^1].Width);
        Assert.Equal(monitor.WorkWidth, tiles.Sum(t => t.Width));
    }

    private static TileRect[] Thirds(int workWidth) =>
    [
        TileCalculator.Calculate(MonitorWith(0, workWidth), Position.LeftThird),
        TileCalculator.Calculate(MonitorWith(0, workWidth), Position.MiddleThird),
        TileCalculator.Calculate(MonitorWith(0, workWidth), Position.RightThird),
    ];

    private static Monitor MonitorWith(int workX, int workWidth, int workY = 32, int workHeight = 1568, int? height = null) =>
        new(1, workX, workY, workWidth, height ?? workHeight, workX, workY, workWidth, workHeight, "MON");

    private static IEnumerable<Monitor> RandomMonitors(Random random, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var width = random.Next(800, 8000);
            var height = random.Next(800, 4000);
            var inset = random.Next(0, 120);
            var x = random.Next(-4000, 4000);
            var y = random.Next(-2000, 2000);

            yield return new Monitor((uint)i, x, y, width, height,
                                     x + inset, y + inset, width - 2 * inset, height - 2 * inset, $"MON-{i}");
        }
    }
}
