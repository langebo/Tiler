using System.Diagnostics;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// The bus the Wayland wire tests run on, taken from the single resolution in
/// <see cref="HelperBus.Bus"/>: a private `dbus-daemon` where one starts (CI), else the live user
/// bus the resolution already vetted. One bus per test class; each test claims the helper's name
/// with its own <see cref="StubHelper"/> and releases it on teardown.
/// </summary>
public sealed class HelperBusFixture : IDisposable
{
    // Only [DbusFact] tests read this. Locally a missing bus skips them; in CI they run on purpose
    // so this throws the resolution reason into the failure message instead of a bare null deref.
    public string Address => HelperBus.Bus.Address
        ?? throw new InvalidOperationException($"no session bus for {HelperBus.BusName}: {HelperBus.Bus.Reason}");

    public void Dispose()
    {
        if (HelperBus.Bus.Pid <= 0)
        {
            return;
        }

        try
        {
            Process.GetProcessById(HelperBus.Bus.Pid).Kill();
        }
        catch (ArgumentException)
        {
            // Already gone; nothing to clean up.
        }
    }
}
