using Tiler.Config;
using Tiler.Engine;
using Tiler.Gui;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The position pictograms' geometry: each mark accents exactly the share of the monitor the binding
/// tiles into, so the row's glyph and the row's name cannot drift apart.
/// </summary>
public sealed class TileIconsTests
{
    private const double EPSILON = 1e-9;

    [Theory]
    [InlineData(Position.Full, 0.0, 0.0, 1.0, 1.0)]
    [InlineData(Position.LeftHalf, 0.0, 0.0, 0.5, 1.0)]
    [InlineData(Position.MiddleHalf, 0.25, 0.0, 0.5, 1.0)]
    [InlineData(Position.RightHalf, 0.5, 0.0, 0.5, 1.0)]
    [InlineData(Position.LeftThird, 0.0, 0.0, 1.0 / 3, 1.0)]
    [InlineData(Position.MiddleThird, 1.0 / 3, 0.0, 1.0 / 3, 1.0)]
    [InlineData(Position.RightThird, 2.0 / 3, 0.0, 1.0 / 3, 1.0)]
    [InlineData(Position.LeftTwoThirds, 0.0, 0.0, 2.0 / 3, 1.0)]
    [InlineData(Position.RightTwoThirds, 1.0 / 3, 0.0, 2.0 / 3, 1.0)]
    [InlineData(Position.LeftQuarter, 0.0, 0.0, 0.25, 1.0)]
    [InlineData(Position.RightQuarter, 0.75, 0.0, 0.25, 1.0)]
    public void Placement_IsTheShareOfTheMonitorThePositionTilesInto(
        Position position, double x, double y, double width, double height)
    {
        var placement = TileIcons.Placement(position);

        Assert.Equal(x, placement.X, EPSILON);
        Assert.Equal(y, placement.Y, EPSILON);
        Assert.Equal(width, placement.Width, EPSILON);
        Assert.Equal(height, placement.Height, EPSILON);
    }

    [Fact]
    public void Placement_StaysInsideTheFieldAndIsNamedForEveryPosition()
    {
        Assert.Equal(ConfigDefaults.Positions.Count, ConfigDefaults.Positions.Select(TileIcons.Placement).Distinct().Count());
        Assert.All(ConfigDefaults.Positions, position =>
        {
            var (x, y, width, height) = TileIcons.Placement(position);
            Assert.InRange(x, 0, 1);
            Assert.InRange(y, 0, 1);
            Assert.True(x + width <= 1 + EPSILON, $"{position} runs past the right edge");
            Assert.True(y + height <= 1 + EPSILON, $"{position} runs past the bottom edge");
            // Every position is a full-height column of the work area: that is what the tile math does.
            Assert.Equal(1.0, height, EPSILON);
        });
    }
}
