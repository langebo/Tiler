using Tiler.Engine;

namespace Tiler.Config;

/// <summary>
/// Built-in defaults from docs/features/settings-config.md, served while the schema is missing or
/// unreadable. The gschema.xml file carries the same values; SchemaFileTests pins the two together.
/// </summary>
internal static class ConfigDefaults
{
    public const string SchemaId = "dev.blange.tiler";
    public const string EnabledPositionsKey = "enabled-positions";
    public const string HelperConsentKey = "helper-consent-given";
    public const bool HelperConsentGiven = false;
    public const string HelperUuidKey = "helper-uuid";
    public const string HelperUuid = "tiler@blange.dev";

    /// <summary>Enum order, which is also the order the enabled list is written in.</summary>
    public static IReadOnlyList<Position> Positions { get; } = Enum.GetValues<Position>();

    public static IReadOnlyList<string> EnabledPositions { get; } = Positions.Select(Token).ToArray();

    /// <summary>The suggestions from docs/features/keybindings.md: two middle positions stay unbound.</summary>
    public static IReadOnlyDictionary<Position, string> Keybindings { get; } = new Dictionary<Position, string>
    {
        [Position.Full] = "<Super>Return",
        [Position.LeftHalf] = "<Super>Left",
        [Position.MiddleHalf] = "",
        [Position.RightHalf] = "<Super>Right",
        [Position.LeftThird] = "<Super>1",
        [Position.MiddleThird] = "",
        [Position.RightThird] = "<Super>3",
        [Position.LeftTwoThirds] = "<Super><Ctrl>Left",
        [Position.RightTwoThirds] = "<Super><Ctrl>Right",
        [Position.LeftQuarter] = "<Super><Alt>Left",
        [Position.RightQuarter] = "<Super><Alt>Right",
    };

    /// <summary>Additive-stable key name: `keybinding-` plus the position's kebab token.</summary>
    public static string KeyName(Position position) => $"keybinding-{Token(position)}";

    public static string Token(Position position) => PositionParser.KebabName(position);
}
