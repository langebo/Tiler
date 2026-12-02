using Tiler.Backends.Wayland;
using Tmds.DBus.Protocol;
using Tmds.DBus.SourceGenerator;

namespace Tiler.DBus;

// What `tiler doctor` tells apart on Wayland; `Running` means the helper answered with `Version`.
internal enum HelperState
{
    NoSessionBus,
    NotInstalled,
    Disabled,
    NotActive,
    Running,
    StateUnknown,
}

internal sealed record HelperReport(HelperState State, string? Version = null);

/// <summary>
/// One raw `org.gnome.Shell.Extensions.GetExtensionInfo` call plus the XDG install-directory check.
/// The helper's own bus name cannot tell "installed but disabled" from "enabled but not loaded",
/// and GNOME only answers that from the shell's extensions manager; a GSettings read would add a
/// GLib binding for the same answer.
/// </summary>
internal static class ShellExtensionsProbe
{
    internal const string EXTENSION_ID = "tiler@blange.dev";
    internal const string SHELL_BUS_NAME = "org.gnome.Shell";

    private const string SHELL_OBJECT_PATH = "/org/gnome/Shell";
    private const string EXTENSIONS_INTERFACE = "org.gnome.Shell.Extensions";

    // GNOME's ExtensionState: 1 enabled, 2 disabled, 3 error. Anything else is a manager this
    // probe does not know, which doctor reports as "state unknown" rather than guessing.
    private const int STATE_ENABLED = 1;
    private const int STATE_DISABLED = 2;

    /// <param name="shellBusName">
    /// A real GNOME session owns <see cref="SHELL_BUS_NAME"/> on the user bus, so the wire tests
    /// answer as the manager under a name of their own.
    /// </param>
    public static async Task<HelperReport> ProbeAsync(string? busAddress, string dataHome,
        string shellBusName = SHELL_BUS_NAME)
    {
        if (busAddress is not { Length: > 0 })
        {
            return new(HelperState.NoSessionBus);
        }

        if (!Directory.Exists(ExtensionDirectory(dataHome)))
        {
            return new(HelperState.NotInstalled);
        }

        var connection = new Connection(busAddress);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is ConnectException or DisconnectedException)
        {
            connection.Dispose();
            return new(HelperState.StateUnknown);
        }

        using (connection)
        {
            // A helper that answers is by definition installed and enabled, so the manager is only
            // asked when the name is unowned: one round trip fewer on the healthy path.
            var version = await HelperVersionAsync(connection).ConfigureAwait(false);
            if (version is not null)
            {
                return new(HelperState.Running, version);
            }

            return await ManagerStateAsync(connection, shellBusName).ConfigureAwait(false) switch
            {
                STATE_ENABLED => new(HelperState.NotActive),
                STATE_DISABLED => new(HelperState.Disabled),
                _ => new(HelperState.StateUnknown),
            };
        }
    }

    private static string ExtensionDirectory(string dataHome) =>
        Path.Combine(dataHome, "gnome-shell", "extensions", EXTENSION_ID);

    /// <summary>
    /// `EnableExtension`/`DisableExtension` on the shell's manager, best-effort (wayland-helper.md
    /// step 5): a freshly copied extension is only scanned at shell start, so an install's call is
    /// a no-op and the `enabled-extensions` entry plus the verify poll decide.
    /// </summary>
    public static async Task SetExtensionEnabledAsync(string? busAddress, bool enabled,
        string shellBusName = SHELL_BUS_NAME)
    {
        if (busAddress is not { Length: > 0 })
        {
            return;
        }

        var connection = new Connection(busAddress);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is ConnectException or DisconnectedException)
        {
            connection.Dispose();
            return;
        }

        using (connection)
        {
            try
            {
                await connection.CallMethodAsync(CreateMessage(), ReadNothing, null).ConfigureAwait(false);
            }
            catch (Exception error) when (error is DBusException or DisconnectedException)
            {
                // No manager (an older shell answers nothing) or a refusal: it stays best-effort.
            }
        }

        MessageBuffer CreateMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(shellBusName, SHELL_OBJECT_PATH, EXTENSIONS_INTERFACE,
                enabled ? "EnableExtension" : "DisableExtension", "s");
            writer.WriteString(EXTENSION_ID);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    // Both methods reply with an empty body; the protocol still asks for a reader.
    private static readonly MessageValueReader<int> ReadNothing = static (Message message, object? _) => 0;

    private static async Task<string?> HelperVersionAsync(Connection connection)
    {
        try
        {
            return await new DevBlangeTiler(connection, WaylandBackend.BUS_NAME, WaylandBackend.OBJECT_PATH)
                .VersionAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is DBusException or DisconnectedException)
        {
            return null;
        }
    }

    private static async Task<int?> ManagerStateAsync(Connection connection, string shellBusName)
    {
        try
        {
            var info = await connection.CallMethodAsync(CreateMessage(), ReadInfo, null).ConfigureAwait(false);
            return StateOf(info);
        }
        catch (Exception error) when (error is DBusException or DisconnectedException)
        {
            // The manager is D-Bus-activated only on newer shells and answers nothing at all on an
            // older one; doctor reports that as unknown state instead of failing the run.
            return null;
        }

        MessageBuffer CreateMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(shellBusName, SHELL_OBJECT_PATH, EXTENSIONS_INTERFACE,
                "GetExtensionInfo", "s");
            writer.WriteString(EXTENSION_ID);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    // GNOME 51 answers `state` as a JS number, i.e. `d` (verified live through `gdbus call`); `u`
    // covers older shells and `i` a manager that answers differently, so no variant type here can
    // turn a disabled helper into "state unknown".
    private static int? StateOf(Dictionary<string, VariantValue> info)
    {
        if (!info.TryGetValue("state", out var state))
        {
            return null;
        }

        return state.Type switch
        {
            VariantValueType.UInt32 => (int)state.GetUInt32(),
            VariantValueType.Int32 => state.GetInt32(),
            VariantValueType.Double => (int)state.GetDouble(),
            _ => null,
        };
    }

    private static readonly MessageValueReader<Dictionary<string, VariantValue>> ReadInfo =
        static (Message message, object? _) => message.GetBodyReader().ReadDictionaryOfStringToVariantValue();
}
