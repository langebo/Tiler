namespace Tiler.Gui;

/// <summary>
/// The dialog's one spacing scale and its nominal size (docs/features/settings-dialog.md "~400×520").
/// Every frame reads these, so a margin is a number in one place instead of per section.
/// </summary>
internal static class Layout
{
    public const int WINDOW_WIDTH = 400;
    public const int WINDOW_HEIGHT = 520;

    // Title bar, top panel and a little slack: a window taller than the display cannot be reached.
    public const int DISPLAY_MARGIN = 120;
    public const int MIN_WINDOW_HEIGHT = 240;

    public const int PAGE_MARGIN = 16;    // around the whole section column
    public const int SECTION_SPACING = 12; // between frames
    public const int FRAME_PADDING = 8;    // inside a frame
    public const int COLUMN_SPACING = 12;  // between a row's cells
    public const int ROW_SPACING = 6;      // between rows, and between buttons in one row
}
