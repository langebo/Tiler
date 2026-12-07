namespace Tiler.Engine;

// Typed engine errors: the CLI renders them once as `tiler: <headline>: <detail>` and exits
// with ExitCode. Subclasses carry the raw context so tests and later callers need no parsing.
public abstract class TilerException(int exitCode, string headline, string detail)
    : Exception($"{headline}: {detail}")
{
    public int ExitCode { get; } = exitCode;
    public string Headline { get; } = headline;
    public string Detail { get; } = detail;
}

// docs/features/cli.md: exit 1 is a parser error, and the message carries the accepted names so
// the reader does not have to run --help to find them.
public sealed class BadUsage(string problem, IReadOnlyList<string> acceptedPositions) : TilerException(
    1,
    "bad usage",
    $"{problem}; expected one of {string.Join(", ", acceptedPositions)}; run tiler --help")
{
    public string Problem { get; } = problem;
}

public sealed class NoBackend(string? sessionTypeValue) : TilerException(
    6,
    "no backend for this session",
    VariableState.IsX11(sessionTypeValue)
        ? "XDG_SESSION_TYPE is x11; tiler supports Wayland sessions only"
        : $"XDG_SESSION_TYPE is {VariableState.Describe(sessionTypeValue)}; set XDG_SESSION_TYPE to wayland")
{
    public string? SessionTypeValue { get; } = sessionTypeValue;
}

public sealed class NoFocusedWindow(string? sessionType) : TilerException(
    2,
    "no focused window",
    $"{(sessionType is null or "" ? "unknown" : sessionType)} session reported no focused window")
{
    public string? SessionType { get; } = sessionType;
}

public sealed class WindowNotTileable(ulong windowId, string reason) : TilerException(
    4,
    "window not tileable",
    $"window {windowId}: {reason}")
{
    public ulong WindowId { get; } = windowId;
    public string Reason { get; } = reason;
}

// docs/features/runtime-geometry.md ## Failure modes: a window on no reported monitor, or a
// monitor id the connection no longer reports, is stale state rather than a bad rectangle.
public sealed class MonitorStateStale(string detail) : TilerException(
    5,
    "monitor state is inconsistent",
    detail);

// The calculator is window-free, so WindowNotTileable's window id does not fit here.
public sealed class MonitorTooSmall(int computedWidth, int computedHeight) : TilerException(
    4,
    "monitor too small for this position",
    $"computed tile {computedWidth}x{computedHeight} is below the {TileCalculator.MIN_TILE_SIZE}px minimum")
{
    public int ComputedWidth { get; } = computedWidth;
    public int ComputedHeight { get; } = computedHeight;
}

public sealed class HelperUnavailable(string busName, string remediation) : TilerException(
    3,
    "tiler helper not active",
    $"D-Bus name {busName} is not owned; {remediation}")
{
    public string BusName { get; } = busName;
    public string Remediation { get; } = remediation;
}

public sealed class ApplyFailed(ulong windowId, TileRect rect, string reason) : TilerException(
    4,
    "window geometry rejected",
    $"window {windowId} at x={rect.X} y={rect.Y} {rect.Width}x{rect.Height}: {reason}")
{
    public ulong WindowId { get; } = windowId;
    public TileRect Rect { get; } = rect;
    public string Reason { get; } = reason;
}

// TL-506: a shortcut list that lost a path whose entry block still has our command is a stale
// read, and writing the union of it would truncate the user's list. 7 is cli.md's "broken state",
// the same verdict `doctor` gives the same facts.
public sealed class KeybindingListUnreadable(IReadOnlyList<string> missingPaths) : TilerException(
    7,
    "shortcut list unreadable",
    "could not read your shortcuts; nothing was changed")
{
    public IReadOnlyList<string> MissingPaths { get; } = missingPaths;
}

// The post-write tripwire: detection only, the caller must not retry the write.
public sealed class KeybindingListInconsistent() : TilerException(
    7,
    "shortcut list inconsistent",
    "shortcuts may be inconsistent — run `tiler doctor`");

// unset, empty and set are three distinct environment states; collapsing two of them sends
// whoever debugs the exit code looking at the wrong cause.
file static class VariableState
{
    public static bool IsX11(string? value) =>
        string.Equals(value?.Trim(), "x11", StringComparison.OrdinalIgnoreCase);

    public static string Describe(string? value) => value switch
    {
        null => "unset",
        "" => "empty",
        _ => $"set to \"{value}\"",
    };
}
