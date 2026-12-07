using System.Text;

namespace Tiler.Gui;

/// <summary>
/// Turns a captured keyval plus its modifier state into the spelling
/// docs/features/keybindings.md ## Default bindings lists (`&lt;Super&gt;&lt;Ctrl&gt;Left`,
/// `&lt;Super&gt;&lt;Ctrl&gt;bracketright`). The conflict check compares those strings verbatim, so
/// GTK's own accelerator printer — which spells Ctrl as `&lt;Primary&gt;` — cannot produce them.
/// Pure by design: the capture path is unit-tested without a display or libgtk.
/// </summary>
internal static class AcceleratorFormat
{
    // GDK modifier masks; Shift is the only one that cannot stand on its own. GDK4 gives Super its
    // own mask, and that is the bit a Wayland session sets; MOD4 is the X11-modifier-name spelling the
    // same modifier can still arrive under, so both are accepted and <Super> is printed once.
    private const uint SHIFT = 0x1;
    private const uint CONTROL = 0x4;
    private const uint MOD1 = 0x8;
    private const uint SUPER = 1u << 26;
    private const uint MOD4 = 0x40;
    private const uint SUPER_MASK = SUPER | MOD4;

    // shortcut: keys outside this table (non-Latin layouts, media keys) are rejected with the inline
    // hint; upgrade to a keymap-aware name lookup when a layout other than Latin-1 must be bindable.
    private static readonly Dictionary<uint, string> NAMED_KEYS = new()
    {
        [0x20] = "space",
        [0x5b] = "bracketleft",
        [0x5c] = "backslash",
        [0x5d] = "bracketright",
        [0xff09] = "Tab",
        [0xff0d] = "Return",
        [0xff51] = "Left",
        [0xff52] = "Up",
        [0xff53] = "Right",
        [0xff54] = "Down",
    };

    /// <summary>
    /// The accelerator string, or null when the press cannot become one: no Ctrl/Alt/Super (Shift
    /// alone does not count) or a key without a name.
    /// </summary>
    internal static string? Format(uint keyval, uint state)
    {
        if ((state & (CONTROL | MOD1 | SUPER_MASK)) == 0 || NameForKey(keyval) is not { } key)
        {
            return null;
        }

        var accelerator = new StringBuilder();
        if ((state & SUPER_MASK) != 0)
        {
            accelerator.Append("<Super>");
        }

        if ((state & CONTROL) != 0)
        {
            accelerator.Append("<Ctrl>");
        }

        if ((state & MOD1) != 0)
        {
            accelerator.Append("<Alt>");
        }

        if ((state & SHIFT) != 0)
        {
            accelerator.Append("<Shift>");
        }

        return accelerator.Append(key).ToString();
    }

    /// <summary>
    /// True for the modifier keys themselves, which the capture box must swallow instead of
    /// reporting as a rejected press.
    /// </summary>
    internal static bool IsModifierKey(uint keyval) => keyval is (>= 0xffe1 and <= 0xffee) or 0xfe03 or 0xff7e;

    private static string? NameForKey(uint keyval)
    {
        if (NAMED_KEYS.TryGetValue(keyval, out var name))
        {
            return name;
        }

        // Printable Latin-1 (keysym == code point there); `<` and `>` would corrupt the string.
        return keyval switch
        {
            >= 0x21 and <= 0x7e when keyval is not (0x3c or 0x3e) => char.ToUpperInvariant((char)keyval).ToString(),
            >= 0xa0 and <= 0xff => char.ToUpperInvariant((char)keyval).ToString(),
            _ => null,
        };
    }
}
