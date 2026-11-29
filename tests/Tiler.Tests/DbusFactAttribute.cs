using Xunit;

namespace Tiler.Tests;

/// <summary>
/// Skips the Wayland wire tests when no session bus could be obtained, so a plain `dotnet test`
/// on a machine without `dbus-daemon` or a user bus stays green — unless it is a CI run, where the
/// tests run and fail on the reason instead. The decision is made here rather than in the fixture
/// because xunit 2 has no runtime skip.
/// </summary>
public sealed class DbusFactAttribute : FactAttribute
{
    public DbusFactAttribute()
    {
        Skip = HelperBus.SkipReason;
    }
}
