using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tiler.X11.Tests;

internal sealed record CliRunResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// Runs the shipping CLI as its own process: a keybinding starts a process, so the exit code and
/// the two streams are what these tests have to hold to account, not the types behind them.
/// </summary>
internal static class CliRun
{
    // `dotnet test` builds src/Tiler from the project reference into its own bin; the copy next
    // to this test assembly keeps the shipping (self-contained) runtimeconfig and does not run.
    private static readonly string Host = Path.Combine(
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")),
        "src", "Tiler", "bin", Configuration, "net11.0", RuntimeInformation.RuntimeIdentifier, "tiler");

    private static string Configuration => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    public static CliRunResult Run(IReadOnlyDictionary<string, string?> environment, params string[] arguments)
    {
        var start = new ProcessStartInfo { RedirectStandardOutput = true, RedirectStandardError = true };
        if (File.Exists(Host))
        {
            start.FileName = Host;
        }
        else
        {
            start.FileName = "dotnet";
            start.ArgumentList.Add("exec");
            start.ArgumentList.Add(Path.ChangeExtension(Host, ".dll"));
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // A null value removes the variable: "unset", "empty" and "set" are three states the CLI
        // has to tell apart, and the test process's own session would leak into the child.
        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("tiler did not start");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill();
            throw new TimeoutException($"tiler {string.Join(' ', arguments)} did not exit within 30 s");
        }

        return new CliRunResult(process.ExitCode, output.Result, error.Result);
    }
}
