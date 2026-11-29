using System.Diagnostics.CodeAnalysis;
using CommandLine;
using Tiler;
using Tiler.Backends;
using Tiler.Backends.X11;
using Tiler.Engine;

internal class Program
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(MoveOptions))]
    private static async Task Main(string[] args)
    {
        await Parser.Default.ParseArguments<MoveOptions>(args).WithParsedAsync(async options =>
        {
            // Inside the parse-success branch: `--version`/`--help` and usage errors (exit 1)
            // keep their behavior even when no session type is set, as under `xvfb-run` in CI.
            try
            {
                var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
                switch (SessionDetector.Resolve(sessionType))
                {
                    case BackendKind.X11:
                        var backend = new BackendFactory(x11: () => new X11Backend()).Create(sessionType);
                        await Repositioner.RepositionFocusedWindowAsync(backend, options.Position, options.Verbose).ConfigureAwait(false);
                        break;
                    case null:
                        // The factory is the single selection point; this branch never tiles.
                        throw new NoBackend(sessionType);
                    default:
                        await Repositioner.RepositionFocusedWindowAsync(options.Position).ConfigureAwait(false);
                        break;
                }
            }
            catch (TilerException error)
            {
                await Console.Error.WriteLineAsync($"tiler: {error.Headline}: {error.Detail}").ConfigureAwait(false);
                Environment.ExitCode = error.ExitCode;
            }
        });
    }
}
