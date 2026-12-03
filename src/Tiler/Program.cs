using System.Diagnostics.CodeAnalysis;
using CommandLine;
using CommandLine.Text;
using Tiler;
using Tiler.Backends;
using Tiler.Backends.Wayland;
using Tiler.Engine;
using Tiler.Gui;

internal class Program
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(MoveOptions))]
    private static async Task Main(string[] args)
    {
        // Subcommands are intercepted before the parser, so the position grammar (and `tiler doctor
        // extra` → exit 1) stays exactly as it is. `install-helper` parses its own two flags.
        if (args is ["doctor"])
        {
            Environment.ExitCode = await Doctor.RunAsync().ConfigureAwait(false);
            return;
        }

        // The two keybinding flags are only reachable through `doctor`, so `tiler --install-keybindings`
        // keeps falling through to the parser's single error line.
        if (args is ["doctor", "--install-keybindings"] or ["doctor", "--remove-keybindings"])
        {
            Environment.ExitCode = KeybindingCommand.Run(remove: args[1] == "--remove-keybindings");
            return;
        }

        if (args is ["install-helper", ..])
        {
            Environment.ExitCode = await HelperInstall.RunAsync(args[1..]).ConfigureAwait(false);
            return;
        }

        // The probe runs before any GTK type is reached: without libgtk-4.so.1 that first touch
        // aborts the process (exit 134), so this notice is the only path left. Exit 8 is cli.md's
        // GUI-unavailable code.
        if (args is ["gui", ..])
        {
            if (!GtkProbe.IsAvailable(GtkProbe.GTK_LIBRARY))
            {
                Console.Error.WriteLine($"tiler: GUI not available: {GtkProbe.GTK_LIBRARY} not found");
                Environment.ExitCode = 8;
                return;
            }

            Environment.ExitCode = DialogShell.Run(args[1..]);
            return;
        }

        // HelpWriter off: the library's default prints the whole help text on any parse error,
        // and cli.md allows exactly one `tiler:` line. --help/--version are rendered below.
        var parser = new Parser(settings => settings.HelpWriter = null);
        var result = await parser.ParseArguments<MoveOptions>(args)
            .WithParsedAsync(RunAsync).ConfigureAwait(false);
        if (result is NotParsed<MoveOptions> notParsed)
        {
            RenderNotParsed(result, notParsed.Errors);
        }
    }

    private static async Task RunAsync(MoveOptions options)
    {
        try
        {
            // Parsed inside the try so a bad position renders through the single error path.
            var position = PositionParser.Parse(options.Position);
            var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");

            // The factory is the single selection point. It throws NoBackend (exit 6) for an
            // unknown or X11 session, so there is no cross-protocol fallback.
            var backend = new BackendFactory(
                wayland: () => new WaylandBackend()).Create(sessionType);

            // The one setup step: every invocation (re)creates the shortcuts it finds missing.
            FirstRun.RegisterKeybindings();

            // A helper older than the embedded one replaces itself here, silently once consent
            // exists; the backend no longer compares versions, so this is the only such check.
            await HelperUpgrade.RunAsync(options.Verbose).ConfigureAwait(false);

            await Repositioner.RepositionFocusedWindowAsync(backend, position, options.Verbose, options.DryRun)
                .ConfigureAwait(false);
        }
        catch (TilerException error)
        {
            Render(error);
        }
    }

    private static void Render(TilerException error)
    {
        Console.Error.WriteLine($"tiler: {error.Headline}: {error.Detail}");
        Environment.ExitCode = error.ExitCode;
    }

    private static void RenderNotParsed(ParserResult<MoveOptions> result, IEnumerable<Error> errors)
    {
        // `--help` and `--version` keep their exit 0 in CI.
        if (errors.Any(error => error.Tag == ErrorType.HelpRequestedError))
        {
            Console.Error.WriteLine(HelpText.AutoBuild(result));
            return;
        }

        if (errors.Any(error => error.Tag == ErrorType.VersionRequestedError))
        {
            Console.Error.WriteLine(HeadingInfo.Default);
            return;
        }

        // The library's own message ("A required value not bound to option name is missing")
        // names no next step; cli.md asks for a complete sentence that does.
        var problem = errors.First() switch
        {
            UnknownOptionError unknown => $"unknown option \"--{unknown.Token}\"",
            MissingValueOptionError or MissingRequiredOptionError => "the position argument is missing",
            SequenceOutOfRangeError => "too many arguments",
            _ => "the command line is not understood",
        };
        Render(new BadUsage(problem, PositionParser.KebabNames));
    }
}
