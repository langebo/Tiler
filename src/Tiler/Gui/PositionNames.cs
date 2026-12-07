using Tiler.Engine;

namespace Tiler.Gui;

/// <summary>
/// The Shortcuts frame's row labels; the kebab token from `ConfigDefaults.Token` is what GSettings,
/// the CLI and the helper store, so it stays the command surface and only the label differs.
/// Pure by design: the mapping is unit-tested without a display.
/// </summary>
internal static class PositionNames
{
    public static string Display(Position position) => position switch
    {
        Position.Full => "Full Screen",
        Position.LeftHalf => "Left Half",
        Position.MiddleHalf => "Middle Half",
        Position.RightHalf => "Right Half",
        Position.LeftThird => "Left Third",
        Position.MiddleThird => "Middle Third",
        Position.RightThird => "Right Third",
        Position.LeftTwoThirds => "Left Two Thirds",
        Position.RightTwoThirds => "Right Two Thirds",
        Position.LeftQuarter => "Left Quarter",
        Position.RightQuarter => "Right Quarter",
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, "no display name"),
    };
}
