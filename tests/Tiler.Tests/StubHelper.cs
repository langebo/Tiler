using Tiler.Backends.Wayland;
using Tmds.DBus.Protocol;

namespace Tiler.Tests;

/// <summary>
/// The fake D-Bus peer for the round-trip tests: owns <c>dev.blange.Tiler</c> on the fixture bus,
/// answers the helper's documented methods from canned JSON, and records the tiles it is asked to
/// apply. While it owns the name, a `tiler` invocation on this machine would talk to the stub;
/// teardown releases it.
/// </summary>
internal sealed class StubHelper : IMethodHandler, IAsyncDisposable
{
    private readonly Connection _connection;

    private StubHelper(Connection connection) => _connection = connection;

    public string WindowsJson { get; set; } = "[]";
    public string MonitorsJson { get; set; } = "[]";
    public string Version { get; set; } = WaylandBackend.HELPER_COMPAT_VERSION;
    public List<(uint WindowId, int X, int Y, uint Width, uint Height)> Applied { get; } = [];

    public static async Task<StubHelper> StartAsync(string address)
    {
        var connection = new Connection(address);
        await connection.ConnectAsync();
        await HelperBus.RequestNameAsync(connection);
        var stub = new StubHelper(connection);
        connection.AddMethodHandler(stub);
        return stub;
    }

    public string Path => HelperBus.ObjectPath;

    // Every reply is prepared inline, so the thread-pool hop would only add latency.
    public bool RunMethodHandlerSynchronously(Message message) => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        switch (context.Request.MemberAsString)
        {
            case "List":
                ReplyString(context, WindowsJson);
                break;
            case "GetMonitors":
                ReplyString(context, MonitorsJson);
                break;
            case "Version":
                ReplyString(context, Version);
                break;
            case "MoveResize":
                var reader = context.Request.GetBodyReader();
                Applied.Add((reader.ReadUInt32(), reader.ReadInt32(), reader.ReadInt32(),
                    reader.ReadUInt32(), reader.ReadUInt32()));
                ReplyEmpty(context);
                break;
            default:
                context.ReplyError("org.freedesktop.DBus.Error.UnknownMethod",
                    $"{context.Request.MemberAsString} is not a helper method");
                break;
        }

        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _connection.RemoveMethodHandler(HelperBus.ObjectPath);
        await HelperBus.ReleaseNameAsync(_connection);
        _connection.Dispose();
    }

    private static void ReplyString(MethodContext context, string value)
    {
        if (context.NoReplyExpected)
        {
            return;
        }

        MessageWriter writer = context.CreateReplyWriter("s");
        writer.WriteString(value);
        context.Reply(writer.CreateMessage());
        writer.Dispose();
    }

    private static void ReplyEmpty(MethodContext context)
    {
        if (context.NoReplyExpected)
        {
            return;
        }

        MessageWriter writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
        writer.Dispose();
    }
}
