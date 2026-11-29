using System.Diagnostics;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// A session bus for the Wayland wire tests, resolved in two steps: a private `dbus-daemon`
/// (CI) or the live user bus (<see cref="HelperBus.UnavailableReason"/> has already vetted it
/// when a <see cref="DbusFactAttribute"/> test runs). One bus per test class; each test claims
/// the helper's name with its own <see cref="StubHelper"/> and releases it on teardown.
/// </summary>
public sealed class HelperBusFixture : IAsyncLifetime
{
    private int _privateBusPid;

    /// <summary>The D-Bus address both the stub and the backend under test connect to.</summary>
    public string Address { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        if (HelperBus.FindOnPath("dbus-daemon") is { } daemon
            && await LaunchPrivateBusAsync(daemon) is { Length: > 0 } privateAddress)
        {
            Address = privateAddress;
            return;
        }

        Address = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") ?? string.Empty;
    }

    public Task DisposeAsync()
    {
        if (_privateBusPid > 0)
        {
            try
            {
                Process.GetProcessById(_privateBusPid).Kill();
            }
            catch (ArgumentException)
            {
                // Already gone; nothing to clean up.
            }
        }

        return Task.CompletedTask;
    }

    private async Task<string?> LaunchPrivateBusAsync(string daemon)
    {
        var startInfo = new ProcessStartInfo(daemon) { RedirectStandardOutput = true };
        startInfo.ArgumentList.Add("--session");
        startInfo.ArgumentList.Add("--print-address");
        startInfo.ArgumentList.Add("--print-pid");
        startInfo.ArgumentList.Add("--fork");
        using var launcher = Process.Start(startInfo);
        if (launcher is null)
        {
            return null;
        }

        var address = await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var pid = await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await launcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        _privateBusPid = int.TryParse(pid, out var parsed) ? parsed : 0;
        return address;
    }
}
