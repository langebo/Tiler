using Tiler.Engine;
using Xunit;

namespace Tiler.Tests;

public class PositionParserTests
{
    [Theory]
    [InlineData("full", Position.Full)]
    [InlineData("left-half", Position.LeftHalf)]
    [InlineData("middle-half", Position.MiddleHalf)]
    [InlineData("right-half", Position.RightHalf)]
    [InlineData("left-third", Position.LeftThird)]
    [InlineData("middle-third", Position.MiddleThird)]
    [InlineData("right-third", Position.RightThird)]
    [InlineData("left-two-thirds", Position.LeftTwoThirds)]
    [InlineData("right-two-thirds", Position.RightTwoThirds)]
    [InlineData("left-quarter", Position.LeftQuarter)]
    [InlineData("right-quarter", Position.RightQuarter)]
    public void Parse_AcceptsTheKebabNameFromTheKeybindingString(string token, Position expected) =>
        Assert.Equal(expected, PositionParser.Parse(token));

    [Theory]
    [InlineData("LEFT_HALF")]
    [InlineData("LeftHalf")]
    [InlineData("left_half")]
    [InlineData("Left-Half")]
    public void Parse_IsCaseAndSeparatorInsensitive(string token) =>
        Assert.Equal(Position.LeftHalf, PositionParser.Parse(token));

    [Fact]
    public void Parse_NamesEveryPositionOnce() =>
        Assert.Equal(11, PositionParser.KebabNames.Distinct().Count());

    [Fact]
    public void Parse_RejectsUnknownTokenWithExitOneAndThePositionList()
    {
        var error = Assert.Throws<BadUsage>(() => PositionParser.Parse("nonsense"));

        Assert.Equal(1, error.ExitCode);
        Assert.All(PositionParser.KebabNames, name => Assert.Contains(name, error.Detail));
    }
}
