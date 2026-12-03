using Tiler.Engine;

namespace Tiler.Config;

/// <summary>
/// Built-in defaults from docs/features/settings-config.md, served while the schema is missing or
/// unreadable. The gschema.xml file carries the same values; SchemaFileTests pins the two together.
/// The binding table avoids every accelerator a stock GNOME 45+ session ships (Super+Ctrl
/// everything, brackets for the halves) so first-run installs cleanly.
/// </summary>
internal static class ConfigDefaults
{
    public const string SchemaId = "dev.blange.tiler";
    public const string EnabledPositionsKey = "enabled-positions";
    public const string HelperConsentKey = "helper-consent-given";
    public const bool HelperConsentGiven = false;
    public const string HelperUuidKey = "helper-uuid";
    public const string HelperUuid = "tiler@blange.dev";
    public const string HelperPromptLastDateKey = "helper-prompt-last-date";
    public const string HelperPromptLastDate = "";
    public const string LogLevelKey = "log-level";
    public const string LogLevel = "warn";

    /// <summary>Enum order, which is also the order the enabled list is written in.</summary>
    public static IReadOnlyList<Position> Positions { get; } = Enum.GetValues<Position>();

    public static IReadOnlyList<string> EnabledPositions { get; } = Positions.Select(Token).ToArray();

    /// <summary>The defaults from docs/features/keybindings.md, chosen so a stock GNOME 45+ session owns none of them.</summary>
    public static IReadOnlyDictionary<Position, string> Keybindings { get; } = new Dictionary<Position, string>
    {
        [Position.Full] = "<Super><Ctrl>Return",
        [Position.LeftHalf] = "<Super><Ctrl>Left",
        [Position.MiddleHalf] = "<Super><Ctrl>bracketright",
        [Position.RightHalf] = "<Super><Ctrl>Right",
        [Position.LeftThird] = "<Super><Ctrl>E",
        [Position.MiddleThird] = "<Super><Ctrl>R",
        [Position.RightThird] = "<Super><Ctrl>T",
        [Position.LeftTwoThirds] = "<Super><Ctrl>D",
        [Position.RightTwoThirds] = "<Super><Ctrl>F",
        [Position.LeftQuarter] = "<Super><Ctrl>bracketleft",
        [Position.RightQuarter] = "<Super><Ctrl>backslash",
    };

    /// <summary>Additive-stable key name: `keybinding-` plus the position's kebab token.</summary>
    public static string KeyName(Position position) => $"keybinding-{Token(position)}";

    public static string Token(Position position) => PositionParser.KebabName(position);
}
