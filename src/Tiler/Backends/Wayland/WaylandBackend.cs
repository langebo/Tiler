using System.Text.Json;
using Tiler.DBus;
using Tiler.Engine;
using Monitor = Tiler.Engine.Monitor;
using Tmds.DBus.Protocol;
using Tmds.DBus.SourceGenerator;

namespace Tiler.Backends.Wayland;

/// <summary>
/// The Wayland backend from docs/architecture/backends.md: a source-generated proxy to our own
/// helper extension over session D-Bus. Every compositor detail lives in the extension, so this
/// type only knows the documented JSON and the wire.
/// </summary>
internal sealed class WaylandBackend : IWindowBackend
{
    // The contract docs/features/wayland-helper.md pins for the extension; the tile path's
    // mismatch handling lives in HelperUpgrade, and a mismatch still tiles in v1.
    internal const string HELPER_COMPAT_VERSION = "1.0.0";
    internal const string REMEDIATION = "run `tiler install-helper`; after install a shell restart may be required";

    internal const string BUS_NAME = "dev.blange.Tiler";
    internal const string OBJECT_PATH = "/dev/blange/Tiler";

    // Doctor's no-arg gather builds a backend per refresh, so sharing has to outlive the instance.
    // A cached connection that dies is dropped by Forget, so a restarted session bus heals without
    // a process restart.
    private static readonly Dictionary<string, Connection> Connections = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly string? _address;

    /// <param name="address">`null` → read `$DBUS_SESSION_BUS_ADDRESS` on first use.</param>
    public WaylandBackend(string? address = null)
    {
        _address = address;
    }

    public string Name => "wayland";

    /// <summary>
    /// Exposed so a test can pin that two instances share one connection, and that a dead one is
    /// dropped: the cached entry for this backend's address, never an instance snapshot.
    /// </summary>
    internal Connection? Connection
    {
        get
        {
            if (BusAddress is not { Length: > 0 } address)
            {
                return null;
            }

            Gate.Wait();
            try
            {
                return Connections.TryGetValue(address, out var shared) ? shared : null;
            }
            finally
            {
                Gate.Release();
            }
        }
    }

    public async Task<IReadOnlyList<Monitor>> GetMonitorsAsync()
    {
        var (_, helper) = await HelperAsync().ConfigureAwait(false);
        var json = await helper.GetMonitorsAsync().ConfigureAwait(false);
        return MonitorsFrom(json);
    }

    public async Task<FocusResult?> GetFocusedWindowAsync()
    {
        var (_, helper) = await HelperAsync().ConfigureAwait(false);
        var json = await helper.ListAsync().ConfigureAwait(false);
        // `List` carries the monitor and client geometry that `GetFocused → (u s)` lacks.
        var focused = WindowsFrom(json).FirstOrDefault(window => window.Focused);
        return focused is null
            ? null
            : new FocusResult(focused.Id, focused.Title, focused.Monitor,
                focused.X, focused.Y, focused.Width, focused.Height);
    }

    public async Task ApplyRectangleAsync(ulong windowId, TileRect rect)
    {
        var (connection, helper) = await HelperAsync().ConfigureAwait(false);
        try
        {
            await helper.MoveResizeAsync((uint)windowId, rect.X, rect.Y,
                (uint)rect.Width, (uint)rect.Height).ConfigureAwait(false);
        }
        catch (DBusException error)
        {
            throw new ApplyFailed(windowId, rect, error.ErrorMessage);
        }
        catch (DisconnectedException)
        {
            await ForgetAsync(connection).ConfigureAwait(false);
            throw new ApplyFailed(windowId, rect, "session bus disconnected during the call");
        }
    }

    /// <summary>The three states `tiler doctor` tells apart: no bus, name unowned, helper present.</summary>
    public async Task<HealthStatus> CheckAsync()
    {
        if (BusAddress is not { Length: > 0 })
        {
            return new HealthStatus(false, "no $DBUS_SESSION_BUS_ADDRESS");
        }

        Connection connection;
        try
        {
            connection = await ConnectionAsync().ConfigureAwait(false);
        }
        catch (HelperUnavailable error)
        {
            return new HealthStatus(false, error.Detail);
        }

        if (await NameOwnerAsync(connection).ConfigureAwait(false) is null)
        {
            return new HealthStatus(false, $"D-Bus name {BUS_NAME} is not owned; {REMEDIATION}");
        }

        var version = await new DevBlangeTiler(connection, BUS_NAME, OBJECT_PATH).VersionAsync().ConfigureAwait(false);
        return version == HELPER_COMPAT_VERSION
            ? new HealthStatus(true, $"helper {version}")
            : new HealthStatus(true, $"helper {version}, expected {HELPER_COMPAT_VERSION}");
    }

    private string? BusAddress => _address ?? Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");

    // Cached connections are never disposed: they live as long as the process (they always did).
    private async Task<Connection> ConnectionAsync()
    {
        if (BusAddress is not { Length: > 0 } address)
        {
            throw new HelperUnavailable(BUS_NAME, REMEDIATION);
        }

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Connections.TryGetValue(address, out var shared))
            {
                return shared;
            }

            var connection = new Connection(address);
            try
            {
                await connection.ConnectAsync().ConfigureAwait(false);
            }
            catch (Exception error) when (error is ConnectException or DisconnectedException)
            {
                // Never cached, so the next call retries the connect on its own.
                connection.Dispose();
                throw new HelperUnavailable(BUS_NAME, REMEDIATION);
            }

            Connections[address] = connection;
            return connection;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Drops the cache entries holding a connection that reported <c>DisconnectedException</c>, so
    /// the next <see cref="ConnectionAsync"/> opens a fresh one instead of handing the dead socket
    /// back. A connection the cache never held (install-helper's own) matches nothing.
    /// </summary>
    private static async Task ForgetAsync(Connection connection)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var dead = Connections
                .Where(entry => ReferenceEquals(entry.Value, connection))
                .Select(entry => entry.Key)
                .ToArray();
            foreach (var address in dead)
            {
                Connections.Remove(address);
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<(Connection Connection, DevBlangeTiler Helper)> HelperAsync()
    {
        var connection = await ConnectionAsync().ConfigureAwait(false);
        if (await NameOwnerAsync(connection).ConfigureAwait(false) is null)
        {
            throw new HelperUnavailable(BUS_NAME, REMEDIATION);
        }

        return (connection, new DevBlangeTiler(connection, BUS_NAME, OBJECT_PATH));
    }

    /// <summary>Shared with install-helper's verify poll; both ask the daemon for the same answer.</summary>
    internal static async Task<string?> NameOwnerAsync(Connection connection)
    {
        var message = CreateMessage();
        try
        {
            return await connection.CallMethodAsync(message, ReadString, null).ConfigureAwait(false);
        }
        catch (DBusException error) when (error.ErrorName == "org.freedesktop.DBus.Error.NameHasNoOwner")
        {
            return null;
        }
        catch (DisconnectedException)
        {
            // The bus went away under this connection; the caller reads null as "name unowned",
            // which for a dead socket means the same red row until the next call reconnects.
            await ForgetAsync(connection).ConfigureAwait(false);
            return null;
        }

        MessageBuffer CreateMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", "GetNameOwner", "s");
            writer.WriteString(BUS_NAME);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    private static readonly MessageValueReader<string> ReadString =
        static (Message message, object? _) => message.GetBodyReader().ReadString();

    private static List<HelperWindow> WindowsFrom(string json) =>
        JsonSerializer.Deserialize(json, DbusJsonContext.Default.ListHelperWindow) ?? [];

    private static IReadOnlyList<Monitor> MonitorsFrom(string json) =>
        (JsonSerializer.Deserialize(json, DbusJsonContext.Default.ListHelperMonitor) ?? [])
        .Select(monitor => new Monitor(monitor.Id, monitor.X, monitor.Y, monitor.Width, monitor.Height,
            monitor.WorkX, monitor.WorkY, monitor.WorkW, monitor.WorkH, monitor.Name))
        .ToList();
}
