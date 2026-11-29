using Tiler.Backends.X11;
using Xunit;

namespace Tiler.X11.Tests;

/// <summary>
/// The three health states `tiler doctor` has to tell apart (TL-203), including the degraded
/// state that is still healthy: RANDR missing, EWMH fallback in use.
/// </summary>
public sealed class X11BackendCheckTests
{
    [XvfbFact]
    public async Task CheckAsyncDistinguishesNoDisplayServerUnreachableAndMissingRandR()
    {
        // `""` is the unset/empty $DISPLAY state: nothing to open, no server needed.
        var noDisplay = await new X11Backend(displayName: "").CheckAsync();
        Assert.False(noDisplay.Ok);
        Assert.Equal("no $DISPLAY", noDisplay.Detail);

        // A display nobody serves (:90-:199 are the private Xvfbs, so stay outside that range).
        var unreachable = await new X11Backend(displayName: ":212").CheckAsync();
        Assert.False(unreachable.Ok);
        Assert.StartsWith("X server unreachable", unreachable.Detail);
        Assert.Contains(":212", unreachable.Detail);

        using var server = XvfbServer.Start(1280, 1024, "-extension", "RANDR");
        using var wire = TestDisplay.Open(server.Display);
        var fallback = await new X11Backend(wire: wire).CheckAsync();
        Assert.True(fallback.Ok);
        Assert.Equal("RANDR unavailable, using EWMH fallback", fallback.Detail);
    }
}
