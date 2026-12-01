using Tiler.Engine;

namespace Tiler.Backends;

public enum BackendKind
{
    X11,
    Wayland,
}

public static class SessionDetector
{
    public static BackendKind? Resolve(string? sessionType) => sessionType?.Trim().ToLowerInvariant() switch
    {
        "x11" => BackendKind.X11,
        "wayland" => BackendKind.Wayland,
        _ => null,
    };
}

// The single place that decides which protocol is active; `$DISPLAY` is never consulted. X11 is
// detected only so it can be rejected with a clear message, never silently tiled through.
public sealed class BackendFactory(Func<IWindowBackend>? wayland = null)
{
    public IWindowBackend Create(string? sessionType = null)
    {
        var provider = SessionDetector.Resolve(sessionType) switch
        {
            BackendKind.Wayland => wayland,
            _ => null,
        };

        return provider?.Invoke() ?? throw new NoBackend(sessionType);
    }
}
