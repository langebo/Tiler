namespace Tiler.Gui;

/// <summary>What one key press in the Shortcuts frame's capture box means.</summary>
internal enum CapturePress
{
    /// <summary>The row is not armed: the press belongs to the button, whose activation arms the box.</summary>
    PassThrough,

    /// <summary>Armed, modifier only: swallowed so the user can still build a combination.</summary>
    Swallow,

    /// <summary>Armed, unusable: the row explains and stays armed for a retry.</summary>
    Reject,

    /// <summary>Armed, Escape: clear the row and end the capture.</summary>
    Clear,

    /// <summary>Armed, a usable combination: write it through and end the capture.</summary>
    Capture,
}

/// <summary>
/// The capture box's arming contract (docs/features/settings-dialog.md § Dialog scope 2): a press is
/// interpreted only while the user has armed that row by clicking its button, and one capture ends the
/// capture. Pure and GTK-free, so the table is unit-tested without a display; the widget layer only
/// carries out the verdict.
/// </summary>
internal static class CaptureArming
{
    private const uint ESCAPE_KEYVAL = 0xff1b;

    internal static CapturePress Decide(bool armed, uint keyval, uint state, out string? accelerator)
    {
        accelerator = null;
        if (!armed)
        {
            return CapturePress.PassThrough;
        }

        if (keyval == ESCAPE_KEYVAL)
        {
            return CapturePress.Clear;
        }

        // Modifiers themselves must not report as a rejected press; the user is still holding them.
        if (AcceleratorFormat.IsModifierKey(keyval))
        {
            return CapturePress.Swallow;
        }

        if (AcceleratorFormat.Format(keyval, state) is not { } formatted)
        {
            return CapturePress.Reject;
        }

        accelerator = formatted;
        return CapturePress.Capture;
    }
}
