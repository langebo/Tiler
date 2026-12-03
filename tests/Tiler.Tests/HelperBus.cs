using System.Diagnostics;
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

    // org.freedesktop.DBus RequestName reply: 1 means this connection owns the name now.
    internal const uint PRIMARY_OWNER = 1;

    // Bounded so a stand-in or a wedged launcher turns into a skip reason, not a hung suite.
    private static readonly TimeSpan BUS_TIMEOUT = TimeSpan.FromSeconds(5);

    // Resolved once: the same record both gates the [DbusFact] tests and supplies the fixture's
    // address, so "a bus was obtained" is one decision. For the live user bus the probe also owns
    // a connection, and a real helper extension installed on this machine must never be shadowed
    // by the stub.
    internal static BusResolution Bus { get; } = Resolve();

    // A run that cannot reach a bus must be red in CI, not green-with-skips: the wire tests went
    // silent that way once. Locally the same reason stays a readable skip.
    internal static string? SkipReason => Bus.Reason is { } reason && Environment.GetEnvironmentVariable("CI") != "true"
        ? reason
        : null;

    // The two-step chain: a private `dbus-daemon` (CI), else the live user bus. A null Reason means
    // a bus was found and is usable.
    private static BusResolution Resolve()
    {
        var failures = new List<string>();

        if (FindOnPath("dbus-daemon") is { } daemon)
        {
            var launched = LaunchPrivateBus(daemon,
                Path.Combine(Path.GetTempPath(), $"tiler-test-bus-{Environment.ProcessId}"));
            if (launched.Reason is null)
            {
                return launched;
            }

            failures.Add(launched.Reason);
        }
        else
        {
            failures.Add("no `dbus-daemon` on PATH");
        }

        if (Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") is not { Length: > 0 } live)
        {
            failures.Add("$DBUS_SESSION_BUS_ADDRESS is unset");
        }
        else if (UnusableReason(live) is { } reason)
        {
            failures.Add($"the live user bus {live} is unusable: {reason}");
        }
        else
        {
            return new(live, 0, null);
        }

        return new(null, 0, string.Join("; ", failures));
    }

    /// <summary>
    /// A private bus gets an explicit listen address: without one, `dbus-daemon --session` asks the
    /// environment for a socket path and refuses to start where that is unset (CI). The print flags
    /// also take an optional file descriptor, so a bare `--print-pid` would be eaten as the address's
    /// descriptor argument; both are pinned to stdout, which is what this reads. The path is a
    /// parameter because the eviction test restarts a bus it owns.
    /// </summary>
    internal static BusResolution LaunchPrivateBus(string daemon, string socketPath)
    {
        var startInfo = new ProcessStartInfo(daemon)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--session");
        startInfo.ArgumentList.Add($"--address=unix:path={socketPath}");
        startInfo.ArgumentList.Add("--print-address=1");
        startInfo.ArgumentList.Add("--print-pid=1");
        startInfo.ArgumentList.Add("--fork");
        try
        {
            using var launcher = Process.Start(startInfo);
            if (launcher is null)
            {
                return new(null, 0, $"`{daemon}` could not be started");
            }

            var address = ReadLine(launcher.StandardOutput);
            var pid = ReadLine(launcher.StandardOutput);
            if (!launcher.WaitForExit((int)BUS_TIMEOUT.TotalMilliseconds))
            {
                return new(null, 0, $"`{daemon} --session` did not exit within {BUS_TIMEOUT.TotalSeconds} s");
            }

            if (address is not { Length: > 0 } || !int.TryParse(pid, out var busPid))
            {
                // The daemon's own complaint is the only readable trace when it refuses to start.
                var stderr = launcher.StandardError.ReadToEnd().Trim();
                return new(null, 0, stderr.Length == 0
                    ? $"`{daemon} --session` printed no bus address"
                    : $"`{daemon} --session` printed no bus address: {stderr}");
            }

            return UnusableReason(address) is { } failure
                ? new(null, 0, $"the private bus {address} is unusable: {failure}")
                : new(address, busPid, null);
        }
        catch (Exception error)
        {
            // Nothing here may escape: this runs in a static initializer during test discovery.
            return new(null, 0, $"`{daemon} --session` could not be run: {error.Message}");
        }
    }

    /// <summary>One bounded attempt at <paramref name="address"/>; `null` means it is a usable bus.</summary>
    private static string? UnusableReason(string address)
    {
        try
        {
            using var connection = new Connection(address);
            connection.ConnectAsync().AsTask().WaitAsync(BUS_TIMEOUT).GetAwaiter().GetResult();
            return NameOwnerAsync(connection).WaitAsync(BUS_TIMEOUT).GetAwaiter().GetResult() is null
                ? null
                : $"a real helper owns {BusName}";
        }
        catch (Exception error)
        {
            return error.Message;
        }
    }

    private static string? ReadLine(StreamReader reader)
    {
        try
        {
            return reader.ReadLineAsync().WaitAsync(BUS_TIMEOUT).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // More than a timeout: a launcher that stays silent leaves the first read pending, so
            // the second one throws "the stream is currently in use".
            return null;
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

    internal static async Task<uint> RequestNameAsync(Connection connection, string name = BusName)
    {
        var message = CreateRequestNameMessage();
        return await connection.CallMethodAsync(message, ReadUInt32, null);

        MessageBuffer CreateRequestNameMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", "RequestName", "su");
            writer.WriteString(name);
            writer.WriteUInt32(0);
            MessageBuffer buffer = writer.CreateMessage();
            writer.Dispose();
            return buffer;
        }
    }

    internal static Task<uint> ReleaseNameAsync(Connection connection, string name = BusName) =>
        CallWithNameAsync(connection, "ReleaseName", ReadUInt32, name);

    private static async Task<T> CallWithNameAsync<T>(Connection connection, string member,
        MessageValueReader<T> reader, string name)
    {
        var message = CreateMessage();
        return await connection.CallMethodAsync(message, reader, null);

        MessageBuffer CreateMessage()
        {
            MessageWriter writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus",
                "org.freedesktop.DBus", member, "s");
            writer.WriteString(name);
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

/// <summary>A resolved session bus, or why none could be obtained; `Pid` is 0 unless one was launched.</summary>
internal sealed record BusResolution(string? Address, int Pid, string? Reason);
