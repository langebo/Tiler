using Tiler.Gui;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The capture box's arming contract (defect E, TL-506): a press is read only after the user clicked
/// that row's button, and one accepted combination ends the capture — otherwise the row keeps eating
/// keystrokes meant for something else and silently rewrites the user's binding.
/// </summary>
public sealed class CaptureArmingTests
{
    private const uint SHIFT = 0x1;
    private const uint CTRL = 0x4;
    private const uint SUPER = 1u << 26;
    private const uint ESCAPE = 0xff1b;
    private const uint LEFT_SHIFT = 0xffe1;
    private const uint B = 0x62;

    [Theory]
    [InlineData(ESCAPE)]
    [InlineData(0x20)]
    [InlineData(0xff0d)]
    [InlineData(B)]
    public void Unarmed_EveryPressPassesThroughSoTheButtonCanArm(uint keyval)
    {
        Assert.Equal(CapturePress.PassThrough, CaptureArming.Decide(false, keyval, SUPER | CTRL, out var accelerator));
        Assert.Null(accelerator);
    }

    [Fact]
    public void Armed_ModifierOnlyPress_IsSwallowedAndStaysArmed()
    {
        Assert.Equal(CapturePress.Swallow, CaptureArming.Decide(true, LEFT_SHIFT, SUPER, out _));
    }

    [Fact]
    public void Armed_Escape_ClearsTheRow()
    {
        Assert.Equal(CapturePress.Clear, CaptureArming.Decide(true, ESCAPE, SUPER | CTRL, out _));
    }

    [Theory]
    [InlineData(B, 0u)]        // no Ctrl/Alt/Super: not a combination
    [InlineData(B, SHIFT)]     // Shift alone does not count
    [InlineData(ESCAPE + 1, CTRL)] // a key that cannot be named
    public void Armed_UnusablePress_RejectsSoTheUserCanRetry(uint keyval, uint state)
    {
        Assert.Equal(CapturePress.Reject, CaptureArming.Decide(true, keyval, state, out var accelerator));
        Assert.Null(accelerator);
    }

    [Fact]
    public void Armed_UsableCombination_CapturesItsAccelerator()
    {
        Assert.Equal(CapturePress.Capture, CaptureArming.Decide(true, B, SUPER | CTRL, out var accelerator));
        Assert.Equal("<Super><Ctrl>B", accelerator);
    }
}
