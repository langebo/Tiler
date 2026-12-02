using Tmds.DBus.Protocol;

namespace Tiler.Tests;

/// <summary>
/// The fake `org.gnome.Shell.Extensions` manager: answers `GetExtensionInfo` in the shell's `a{sv}`
/// shape so doctor's enabled/disabled split can be proven without a GNOME session, and records the
/// `EnableExtension`/`DisableExtension` calls install-helper makes. It claims a name of its own
/// because a real session holds `org.gnome.Shell` on the user bus.
/// </summary>
internal sealed class StubExtensionsManager : IMethodHandler, IAsyncDisposable
{
    internal const string BUS_NAME = "dev.blange.Tiler.TestShell";
    internal const string OBJECT_PATH = "/org/gnome/Shell";

    private readonly Connection _connection;

    private StubExtensionsManager(Connection connection) => _connection = connection;

    /// <summary>
    /// GNOME's ExtensionState as the shell reports it: 1 enabled, 2 disabled, 3 error. A variant so a
    /// test can pin the double GNOME 51 sends (`2.0`) as well as the `u` older shells send.
    /// </summary>
    public VariantValue State { get; set; } = 1u;

    public string Version { get; set; } = "1.0.0";

    /// <summary>The enable/disable calls seen, in order, so a mirror-uninstall can be proven.</summary>
    public List<string> ExtensionCalls { get; } = [];

    public static async Task<StubExtensionsManager> StartAsync(string address)
    {
        var connection = new Connection(address);
        await connection.ConnectAsync();
        if (await HelperBus.RequestNameAsync(connection, BUS_NAME) != HelperBus.PRIMARY_OWNER)
        {
            connection.Dispose();
            throw new InvalidOperationException(
                $"{BUS_NAME} is already owned; the extensions stub needs a bus without a real shell on it");
        }

        var stub = new StubExtensionsManager(connection);
        connection.AddMethodHandler(stub);
        return stub;
    }

    public string Path => OBJECT_PATH;

    public bool RunMethodHandlerSynchronously(Message message) => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        if (context.Request.MemberAsString is "EnableExtension" or "DisableExtension")
        {
            ExtensionCalls.Add(context.Request.MemberAsString);
            if (!context.NoReplyExpected)
            {
                MessageWriter reply = context.CreateReplyWriter(null);
                context.Reply(reply.CreateMessage());
                reply.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        if (context.Request.MemberAsString != "GetExtensionInfo")
        {
            context.ReplyError("org.freedesktop.DBus.Error.UnknownMethod",
                $"{context.Request.MemberAsString} is not a manager method");
            return ValueTask.CompletedTask;
        }

        if (context.NoReplyExpected)
        {
            return ValueTask.CompletedTask;
        }

        MessageWriter writer = context.CreateReplyWriter("a{sv}");
        writer.WriteDictionary(new Dictionary<string, VariantValue>
        {
            ["state"] = State,
            ["version"] = Version,
        });
        context.Reply(writer.CreateMessage());
        writer.Dispose();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _connection.RemoveMethodHandler(OBJECT_PATH);
        await HelperBus.ReleaseNameAsync(_connection, BUS_NAME);
        _connection.Dispose();
    }
}
