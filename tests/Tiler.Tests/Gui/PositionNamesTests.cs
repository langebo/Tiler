using Tiler.Config;
using Tiler.Gui;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The Shortcuts frame's row labels: a settings window says "Left Half", not the kebab token the CLI
/// and GSettings use. The token itself is pinned by <see cref="PositionParserTests"/> and unchanged.
/// </summary>
public sealed class PositionNamesTests
{
    [Fact]
    public void Display_NamesEveryPositionInTitleCase()
    {
        var names = ConfigDefaults.Positions.Select(PositionNames.Display).ToArray();
        Assert.Equal(ConfigDefaults.Positions.Count, names.Distinct().Count());
        Assert.All(names, name => Assert.Matches("^[A-Z][a-z]+( [A-Z][a-z]+)*$", name));
    }

    [Fact]
    public void Display_DiffersFromTheCliToken() =>
        Assert.All(ConfigDefaults.Positions, position =>
            Assert.NotEqual(ConfigDefaults.Token(position), PositionNames.Display(position)));
}
