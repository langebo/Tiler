using Tiler.Gui;
using Xunit;

namespace Tiler.Tests;

public class GtkProbeTests
{
    // The probe has to fail soft: on a machine without GTK4 `tiler gui` prints the notice and exits
    // 8, so anything thrown here would resurface as the exit-134 crash it exists to prevent.
    [Fact]
    public void MissingLibraryReadsAsUnavailable() =>
        Assert.False(GtkProbe.IsAvailable("libtiler-nonexistent.so.99"));
}
