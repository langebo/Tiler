using Tiler.Backends;
using Tiler.Backends.Wayland;
using Tiler.Config;
using Tiler.DBus;
using Tmds.DBus.Protocol;

namespace Tiler;

/// <summary>
/// The install seams of `tiler install-helper` (docs/features/wayland-helper.md steps 1-7): every
/// environment the command reads or writes is injected, so the consent, enable, timeout and
/// uninstall paths run headless.
/// </summary>
internal sealed record HelperInstallSeams
{
    public required string? SessionType { get; init; }

    public required string DataHome { get; init; }

    /// <summary>
    /// Both stores are built on first use: a non-Wayland session reports "not needed here" without
    /// opening GSettings (or GLib) at all.
    /// </summary>
    public required Lazy<GSettingsConfig> Config { get; init; }

    /// <summary>The external `org.gnome.shell` schema, which holds `enabled-extensions`.</summary>
    public required Lazy<IGSettings> Shell { get; init; }

    public string? BusAddress { get; init; }

    /// <summary>False when stdin is not a terminal: the consent question has nobody to answer it.</summary>
    public bool Interactive { get; init; }

    public bool Yes { get; init; }

    public bool Remove { get; init; }

    public TextReader Input { get; init; } = TextReader.Null;

    public TextWriter Output { get; init; } = TextWriter.Null;

    public TextWriter Error { get; init; } = TextWriter.Null;

    /// <summary>The verify poll's sleep; the tests pass a completed task so the 10 s budget is not spent.</summary>
    public Func<TimeSpan, Task> Delay { get; init; } = Task.Delay;

    /// <summary>See <see cref="ShellExtensionsProbe.SetExtensionEnabledAsync"/>: a wire-test seam.</summary>
    public string ShellBusName { get; init; } = ShellExtensionsProbe.SHELL_BUS_NAME;
}

/// <summary>
/// `tiler install-helper` from docs/features/wayland-helper.md steps 1-7: one plain-language
/// question, then the embedded extension lands in the XDG data dir and is switched on for the
/// shell. `--remove` mirrors the install and keeps the consent record, so a reinstall asks nothing.
/// </summary>
internal static class HelperInstall
{
    internal const string SHELL_SCHEMA_ID = "org.gnome.shell";
    internal const string ENABLED_EXTENSIONS_KEY = "enabled-extensions";
    internal const string PROMPT = "Continue? [y/N] ";
    internal const string EXTENSION_JS_RESOURCE = "Tiler.Helper.extension.js";
    internal const string METADATA_JSON_RESOURCE = "Tiler.Helper.metadata.json";

    internal const string NOT_NEEDED = "not needed here: tiler only needs the helper on Wayland; nothing was changed";
    internal const string DECLINED = "nothing was installed";
    internal const string INSTALLED = "helper installed and running: tiling works in this session";
    internal const string NO_TTY = "consent needs a terminal, or run `tiler install-helper --yes`";
    internal const string RELOAD =
        "log out and back in so the shell loads the new extension, then run `tiler install-helper` again";
    internal const string ENABLE_FAILED =
        "the extension files are in place but the shell will not load them: `org.gnome.shell` settings are not writable here";
    internal const string DISABLE_FAILED =
        "the extension files are gone but it is still in your enabled GNOME extensions: `org.gnome.shell` settings are not writable here";
    internal const string REMOVED = "helper removed; your consent is kept, so a later install will not ask again";
    internal const string NOTHING_TO_REMOVE = "helper was not installed; nothing to remove";

    private static readonly TimeSpan VERIFY_TIMEOUT = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan VERIFY_POLL = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// wayland-helper.md step 2: what will be written, what the shell will do, what the extension
    /// can do, and what it will not. Five lines so the question fits on one screen.
    /// </summary>
    internal static IReadOnlyList<string> ConsentLines { get; } =
    [
        "tiler needs a small GNOME extension to move windows on Wayland. It will:",
        "  · copy the extension into ~/.local/share/gnome-shell/extensions/tiler@blange.dev",
        "  · add it to your enabled GNOME extensions, so the shell starts it",
        "The extension can move, resize and close any window when tiler asks it to; it reads no input, opens no network connections and runs no shell commands.",
        "Its source is in the Tiler project, so you can read everything it does.",
    ];

    /// <summary>Production wiring: flags from the command line, every other seam from the session.</summary>
    public static Task<int> RunAsync(string[] arguments)
    {
        if (TryParse(arguments, out var yes, out var remove) is { } problem)
        {
            Console.Error.WriteLine($"tiler: bad usage: {problem}");
            return Task.FromResult(1);
        }

        return RunAsync(new HelperInstallSeams
        {
            SessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            DataHome = Doctor.DataHome(),
            Config = new(() => new GSettingsConfig(Console.Error)),
            Shell = new(() => GirCoreGSettings.Open(SHELL_SCHEMA_ID)),
            BusAddress = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"),
            Interactive = !Console.IsInputRedirected,
            Yes = yes,
            Remove = remove,
            Input = Console.In,
            Output = Console.Out,
            Error = Console.Error,
        });
    }

    internal static async Task<int> RunAsync(HelperInstallSeams seams)
    {
        // wayland-helper.md step 1: the helper exists for Wayland sessions only.
        if (SessionDetector.Resolve(seams.SessionType) != BackendKind.Wayland)
        {
            seams.Output.WriteLine(NOT_NEEDED);
            return 0;
        }

        return seams.Remove
            ? await RemoveAsync(seams).ConfigureAwait(false)
            : await InstallAsync(seams).ConfigureAwait(false);
    }

    /// <summary>Shared with <see cref="HelperUpgrade"/>: the tile path asks the same question inline.</summary>
    internal static async Task<int> InstallAsync(HelperInstallSeams seams)
    {
        var config = seams.Config.Value;

        // Steps 2-3: one question, once ever.
        if (!config.HelperConsentGiven && !seams.Yes)
        {
            if (!seams.Interactive)
            {
                seams.Error.WriteLine($"tiler: {NO_TTY}");
                return 1;
            }

            foreach (var line in ConsentLines)
            {
                seams.Output.WriteLine(line);
            }

            seams.Output.Write(PROMPT);
            if (await ReadAnswerAsync(seams).ConfigureAwait(false) is not ("y" or "yes"))
            {
                seams.Output.WriteLine(DECLINED);
                return 0;
            }
        }

        config.SetHelperConsentGiven(true);
        config.SetHelperUuid(ConfigDefaults.HelperUuid);

        // Step 4: user-local, no root; an overwrite is also the whole upgrade story.
        Extract(seams.DataHome);

        // Step 5: the GSettings entry is load-bearing, the manager call is best-effort.
        if (!SetEnabledExtension(seams.Shell.Value, enabled: true))
        {
            seams.Error.WriteLine($"tiler: {ENABLE_FAILED}");
            return 3;
        }

        await ShellExtensionsProbe.SetExtensionEnabledAsync(seams.BusAddress, enabled: true, seams.ShellBusName)
            .ConfigureAwait(false);

        // Step 6: the bus name is the oracle; timeout means the shell must scan the extension first.
        if (await HelperRunningAsync(seams).ConfigureAwait(false))
        {
            seams.Output.WriteLine(INSTALLED);
            return 0;
        }

        seams.Error.WriteLine($"tiler: helper installed, shell restart required: {RELOAD}");
        return 3;
    }

    private static async Task<int> RemoveAsync(HelperInstallSeams seams)
    {
        var directory = ExtensionDirectory(seams.DataHome);
        var installed = Directory.Exists(directory);
        if (installed)
        {
            Directory.Delete(directory, recursive: true);
        }

        if (!SetEnabledExtension(seams.Shell.Value, enabled: false))
        {
            seams.Error.WriteLine($"tiler: {DISABLE_FAILED}");
            return 3;
        }

        await ShellExtensionsProbe.SetExtensionEnabledAsync(seams.BusAddress, enabled: false, seams.ShellBusName)
            .ConfigureAwait(false);

        // Step 7: the consent record stays, so a reinstall arrives without a question.
        seams.Output.WriteLine(installed ? REMOVED : NOTHING_TO_REMOVE);
        return 0;
    }

    /// <summary>Null when the flags are understood; otherwise the sentence `tiler: bad usage:` shows.</summary>
    internal static string? TryParse(string[] arguments, out bool yes, out bool remove)
    {
        yes = false;
        remove = false;
        foreach (var argument in arguments)
        {
            switch (argument)
            {
                case "--yes":
                    yes = true;
                    break;
                case "--remove":
                    remove = true;
                    break;
                default:
                    return $"unexpected argument \"{argument}\"; run `tiler install-helper [--yes | --remove]`";
            }
        }

        return yes && remove ? "`--yes` and `--remove` cannot be combined" : null;
    }

    private static async Task<string?> ReadAnswerAsync(HelperInstallSeams seams) =>
        (await seams.Input.ReadLineAsync().ConfigureAwait(false))?.Trim().ToLowerInvariant();

    /// <summary>
    /// `enabled-extensions` is what the shell actually loads, so a store that cannot be written is
    /// a hard failure (wayland-helper.md step 5); foreign entries keep their order and the uuid is
    /// never listed twice.
    /// </summary>
    internal static bool SetEnabledExtension(IGSettings shell, bool enabled)
    {
        if (shell is not { SchemaInstalled: true })
        {
            return false;
        }

        try
        {
            var others = shell.GetStrv(ENABLED_EXTENSIONS_KEY)
                .Where(id => id != ShellExtensionsProbe.EXTENSION_ID)
                .ToArray();
            shell.SetStrv(ENABLED_EXTENSIONS_KEY,
                enabled ? [.. others, ShellExtensionsProbe.EXTENSION_ID] : others);
            return true;
        }
        catch (Exception)
        {
            // Same contract as the config layer: an unwritable store is reported, never a crash.
            return false;
        }
    }

    internal static string ExtensionDirectory(string dataHome) =>
        Path.Combine(dataHome, "gnome-shell", "extensions", ShellExtensionsProbe.EXTENSION_ID);

    /// <summary>Shared with <see cref="HelperUpgrade"/>: an upgrade is this same overwrite.</summary>
    internal static void Extract(string dataHome)
    {
        var directory = ExtensionDirectory(dataHome);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        Directory.CreateDirectory(directory);
        ExtractResource(EXTENSION_JS_RESOURCE, Path.Combine(directory, "extension.js"));
        ExtractResource(METADATA_JSON_RESOURCE, Path.Combine(directory, "metadata.json"));
    }

    private static void ExtractResource(string resourceName, string path)
    {
        using var embedded = typeof(HelperInstall).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"{resourceName} is missing from the embedded resources");
        using var target = File.Create(path);
        embedded.CopyTo(target);
    }

    /// <summary>
    /// Step 6: wait for the helper's bus name, ≤ 10 s. A freshly enabled extension only answers
    /// after the shell has scanned it, and on Wayland that scan happens at shell start.
    /// </summary>
    private static async Task<bool> HelperRunningAsync(HelperInstallSeams seams)
    {
        if (seams.BusAddress is not { Length: > 0 } address)
        {
            return false;
        }

        var connection = new Connection(address);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is ConnectException or DisconnectedException)
        {
            connection.Dispose();
            return false;
        }

        using (connection)
        {
            for (var waited = TimeSpan.Zero; ; waited += VERIFY_POLL)
            {
                if (await WaylandBackend.NameOwnerAsync(connection).ConfigureAwait(false) is not null)
                {
                    return true;
                }

                if (waited >= VERIFY_TIMEOUT)
                {
                    return false;
                }

                await seams.Delay(VERIFY_POLL).ConfigureAwait(false);
            }
        }
    }
}
