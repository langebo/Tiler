using CommandLine;
using Tiler.Engine;

namespace Tiler;

public record MoveOptions
{
    [Value(0, Required = true, MetaName = "Position", HelpText = "One of: full, left-half, middle-half, right-half, left-third, middle-third, right-third, left-two-thirds, right-two-thirds, left-quarter, right-quarter (case-insensitive).")]
    public string Position { get; set; } = "";

    [Option("verbose", HelpText = "Print the resolved rectangle on stderr.")]
    public bool Verbose { get; set; }

    [Option("dry-run", HelpText = "Print the resolved rectangle without applying it.")]
    public bool DryRun { get; set; }
}

/// <summary>
/// docs/features/cli.md: the position is one of the 11 names, case-insensitive, and the
/// keybinding string is the kebab form (`tiler left-half`) — which CommandLineParser cannot bind
/// to the enum, so the token arrives as a string and turns into a Position here.
/// </summary>
public static class PositionParser
{
    private static readonly (Position Position, string Kebab)[] Names =
    [
        (Position.Full, "full"),
        (Position.LeftHalf, "left-half"),
        (Position.MiddleHalf, "middle-half"),
        (Position.RightHalf, "right-half"),
        (Position.LeftThird, "left-third"),
        (Position.MiddleThird, "middle-third"),
        (Position.RightThird, "right-third"),
        (Position.LeftTwoThirds, "left-two-thirds"),
        (Position.RightTwoThirds, "right-two-thirds"),
        (Position.LeftQuarter, "left-quarter"),
        (Position.RightQuarter, "right-quarter"),
    ];

    public static IReadOnlyList<string> KebabNames { get; } = Names.Select(entry => entry.Kebab).ToArray();

    /// <summary>The CLI spelling; the GSettings keys and the enabled-positions list reuse it.</summary>
    public static string KebabName(Position position) => Names.Single(entry => entry.Position == position).Kebab;

    public static Position Parse(string token) =>
        TryParse(token, out var position) ? position : throw new BadUsage($"unknown position \"{token}\"", KebabNames);

    public static bool TryParse(string token, out Position position)
    {
        var normalized = Normalize(token);
        foreach (var (candidate, kebab) in Names)
        {
            if (Normalize(kebab) == normalized)
            {
                position = candidate;
                return true;
            }
        }

        position = default;
        return false;
    }

    // "left-half", "LEFT_HALF" and "LeftHalf" are the same token.
    private static string Normalize(string token) => token.Replace("-", "").Replace("_", "").ToLowerInvariant();
}
