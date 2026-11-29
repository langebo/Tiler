using Tmds.DBus.Protocol;

namespace Tiler.Tests;

/// <summary>
/// The session-bus bits the Wayland tests need beyond the shipping proxy: the availability
/// decision the <see cref="DbusFactAttribute"/> gates on, and the daemon calls a fake peer needs
/// to claim and release the helper's name. Every client call under test still goes through the
/// generated proxy in Tiler.dll.
/// </summary>
internal static class HelperBus
{
    internal const string BusName = "dev.blange.Tiler";
    internal const string ObjectPath = "/dev/blange/Tiler";

    // Resolved once: for the live user bus the pre-flight probe owns a connection, and a real
    // helper extension installed on this machine must never be shadowed by the stub.
    internal static string? UnavailableReason { get; } = Resolve();

    /// <summary>Same three-step chain the fixture launches from; `null` means a bus is obtainable.</summary>
    private static string? Resolve()
    {
        if (FindOnPath("dbus-daemon") is not null)
        {
            return null;
        }

        if (Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") is not { Length: > 0 } address)
        {
            return "no `dbus-daemon` on PATH and $DBUS_SESSION_BUS_ADDRESS is unset";
        }

        try
        {
            using var connection = new Connection(address);
            connection.ConnectAsync().GetAwaiter().GetResult();
            return NameOwnerAsync(connection).GetAwaiter().GetResult() is null
                ? null
                : $"a real helper owns {BusName} on the live user bus {address}";
        }
        catch (Exception error)
        {
            return $"the live user bus {address} is unreachable: {error.Message}";
        }
    }

    internal static string? FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
        .Split(':', StringSplitOptions.RemoveEmptyEntries)
        .Select(directory => Path.Combine(directory, name))
        .FirstOrDefault(File.Exists);

    internal static async Task<string?> NameOwnerAsync(Connection connection)
    {
        var message = CreateNameOwnerMessage();
        try
        {
            return await connection.CallMethodAsync(message, ReadString, null);
        }
        catch (DBusException error) when (error.ErrorName == "org.freedesktop.DBus.Error.NameHasNoOwner")
        {
            return null;
        }

        MessageBuffer CreateNameOwnerMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", "GetNameOwner", "s");
            writer.WriteString(BusName);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    internal static async Task<uint> RequestNameAsync(Connection connection)
    {
        var message = CreateRequestNameMessage();
        return await connection.CallMethodAsync(message, ReadUInt32, null);

        MessageBuffer CreateRequestNameMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", "RequestName", "su");
            writer.WriteString(BusName);
            writer.WriteUInt32(0);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    internal static Task<uint> ReleaseNameAsync(Connection connection) =>
        CallWithNameAsync(connection, "ReleaseName", ReadUInt32);

    private static async Task<T> CallWithNameAsync<T>(Connection connection, string member, MessageValueReader<T> reader)
    {
        var message = CreateMessage();
        return await connection.CallMethodAsync(message, reader, null);

        MessageBuffer CreateMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", member, "s");
            writer.WriteString(BusName);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    private static readonly MessageValueReader<string> ReadString =
        static (Message message, object? _) => message.GetBodyReader().ReadString();

    private static readonly MessageValueReader<uint> ReadUInt32 =
        static (Message message, object? _) => message.GetBodyReader().ReadUInt32();
}
