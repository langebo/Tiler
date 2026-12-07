using Tiler.Gui;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The capture box's spelling contract: the strings it produces are compared verbatim against
/// docs/features/keybindings.md ## Default bindings by the conflict check, so the tokens and their
/// order are pinned here.
/// </summary>
public sealed class AcceleratorFormatTests
{
    private const uint SHIFT = 0x1;
    private const uint CTRL = 0x4;
    private const uint ALT = 0x8;

    // GDK_SUPER_MASK: what a Super press carries on a Wayland session. GDK_MOD4_MASK is the older
    // spelling the same modifier can arrive under; both must format as one <Super>.
    private const uint SUPER = 1u << 26;
    private const uint MOD4 = 0x40;

    [Theory]
    [InlineData(0xff0d, "Return")]
    [InlineData(0xff51, "Left")]
    [InlineData(0xff53, "Right")]
    [InlineData(0x5b, "bracketleft")]
    [InlineData(0x5d, "bracketright")]
    [InlineData(0x5c, "backslash")]
    [InlineData(0xff09, "Tab")]
    public void DefaultTableSpellings_FormatToTheStringsTheConflictCheckCompares(uint keyval, string name)
    {
        Assert.Equal($"<Super><Ctrl>{name}", AcceleratorFormat.Format(keyval, SUPER | CTRL));
    }

    [Fact]
    public void LettersAndDigits_FormatAsASingleUpperCharacter()
    {
        Assert.Equal("<Super><Ctrl>E", AcceleratorFormat.Format(0x65, SUPER | CTRL));
        Assert.Equal("<Super><Alt>L", AcceleratorFormat.Format(0x6c, SUPER | ALT));
        Assert.Equal("<Ctrl>5", AcceleratorFormat.Format(0x35, CTRL));
    }

    [Fact]
    public void Modifiers_FormatInTheCanonicalOrderSuperCtrlAltShift()
    {
        Assert.Equal("<Super><Ctrl><Alt><Shift>A",
            AcceleratorFormat.Format(0x61, SUPER | CTRL | ALT | SHIFT));
    }

    [Theory]
    [InlineData(0x62, SUPER | CTRL, "<Super><Ctrl>B")]
    [InlineData(0x68, SUPER, "<Super>H")]
    [InlineData(0x68, SUPER | ALT, "<Super><Alt>H")]
    [InlineData(0x62, MOD4, "<Super>B")]
    [InlineData(0x62, MOD4 | CTRL, "<Super><Ctrl>B")]
    public void SuperInEitherGdkSpelling_CountsAsAModifierAndPrintsOnce(uint keyval, uint state, string expected)
    {
        Assert.Equal(expected, AcceleratorFormat.Format(keyval, state));
    }

    [Theory]
    [InlineData(0x6c, 0x0)]
    [InlineData(0x6c, SHIFT)]
    [InlineData(0x5d, SHIFT)]
    public void PressesWithoutCtrlAltOrSuper_AreRejected(uint keyval, uint state)
    {
        Assert.Null(AcceleratorFormat.Format(keyval, state));
    }

    [Theory]
    [InlineData(0x1234)] // a keysym outside the supported table
    [InlineData(0xffbe)] // F1, not in the table yet
    public void UnknownKeys_AreRejected(uint keyval)
    {
        Assert.Null(AcceleratorFormat.Format(keyval, CTRL));
    }

    [Theory]
    [InlineData(0x1234, SUPER)] // the hint path: a Super press with no nameable key
    [InlineData(0xffbe, SUPER)]
    [InlineData(0x3c, SUPER | CTRL)] // '<' would corrupt the accelerator string
    [InlineData(0x3e, MOD4)]
    public void SuperWithAKeyThatCannotBeNamed_IsRejected(uint keyval, uint state)
    {
        Assert.Null(AcceleratorFormat.Format(keyval, state));
    }

    [Theory]
    [InlineData(0xffe1)] // Shift_L
    [InlineData(0xffe3)] // Control_L
    [InlineData(0xffeb)] // Super_L
    [InlineData(0xfe03)] // ISO_Level3_Shift
    public void ModifierKeys_Themselves_AreRecognisedAsSuch(uint keyval)
    {
        Assert.True(AcceleratorFormat.IsModifierKey(keyval));
        Assert.Null(AcceleratorFormat.Format(keyval, SUPER | CTRL));
    }

    [Fact]
    public void Letters_AreNotModifierKeys()
    {
        Assert.False(AcceleratorFormat.IsModifierKey(0x6c));
    }
}
