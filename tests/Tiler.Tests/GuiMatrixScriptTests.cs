using System.Diagnostics;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// `scripts/gui-matrix-rss.sh`: TL-506's Run 1. The numbers it records only exist on a real GNOME
/// session, so what is pinned here is the script's own logic — the isolation proof that aborts
/// before the product runs, the 50-cycle verdict, and the two rules that turn a run into evidence:
/// the 2 MiB quintile RSS rule and zero gircore wrapper-lifetime warnings. Stubs for `dconf` and
/// the product go on PATH; `XDG_CONFIG_HOME`, `TMPDIR` and `STUB_STATE` keep every run in a temp
/// directory, so the developer's own dconf is never in play.
/// </summary>
public sealed class GuiMatrixScriptTests : IDisposable
{
    private static readonly string STUBS = Path.Combine(AppContext.BaseDirectory, "GuiMatrixStubs");

    private readonly string _root = Directory.CreateTempSubdirectory("tiler-gui-matrix-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [BashFact]
    public async Task LeakingDconf_AbortsBeforeTheProductRuns()
    {
        // Every profile answers from the caller's db: the canary becomes visible there, which is
        // the one thing the harness must never let slide into a product run.
        var run = await RunAsync(leak: true);

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("ISOLATION PROOF FAILED", run.Output);
        Assert.False(File.Exists(Path.Combine(_root, "state", "gui-invoked")));
    }

    [BashFact]
    public async Task CompliantIsolation_RunsFiftyCyclesAndPasses()
    {
        var run = await RunAsync();

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("isolation proof: canary visible under the isolated profile", run.Output);
        Assert.Contains("50-cycle run: exit 0, first-frame-ms 12.3", run.Output);
        Assert.Contains("wrapper lifetime: 0 gircore warnings", run.Output);
        Assert.Contains("RSS: pass", run.Output);
        Assert.Contains("verdict: pass", run.Output);
        Assert.Contains("--- doctor paste ---", run.Output);
        Assert.True(File.Exists(Path.Combine(_root, "state", "gui-invoked")));

        // The curve is attached evidence, not just a verdict.
        var runDir = Path.TrimEndingDirectorySeparator(
            run.Output.Split('\n').Single(line => line.StartsWith("run dir: "))["run dir: ".Length..].Trim());
        Assert.True(File.Exists(Path.Combine(runDir, "rss.csv")));
    }

    [BashFact]
    public async Task GircoreWrapperWarnings_FailTheVerdict()
    {
        var run = await RunAsync(guiWarning: true);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("wrapper lifetime: fail (1 gircore warning(s)", run.Output);
        Assert.Contains("verdict: fail", run.Output);
    }

    [BashFact]
    public async Task GrowingRssCurve_FailsTheTwoMiBQuintileRule()
    {
        var samples = Path.Combine(_root, "samples.csv");
        File.WriteAllLines(samples, Enumerable.Range(0, 50).Select(index => $"{index * 100},{40000 + index * 1000}"));

        var run = await RunAsync(rssSamples: samples);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("RSS: fail, quintile medians (KiB): 44500 54500 64500 74500 84500", run.Output);
    }

    [BashFact]
    public async Task FlatRssCurve_PassesTheTwoMiBQuintileRule()
    {
        var samples = Path.Combine(_root, "samples.csv");
        File.WriteAllLines(samples, Enumerable.Range(0, 50).Select(index => $"{index * 100},{40000 + index % 3}"));

        var run = await RunAsync(rssSamples: samples);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("RSS: pass", run.Output);
    }

    private async Task<(int ExitCode, string Output)> RunAsync(bool leak = false, bool guiWarning = false,
        string? rssSamples = null)
    {
        var scripts = Directory.CreateDirectory(Path.Combine(_root, "scripts")).FullName;
        var script = Path.Combine(scripts, "gui-matrix-rss.sh");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "GuiMatrixScript", "gui-matrix-rss.sh"), script);

        var state = Directory.CreateDirectory(Path.Combine(_root, "state")).FullName;
        var configHome = Directory.CreateDirectory(Path.Combine(_root, "config")).FullName;
        Directory.CreateDirectory(Path.Combine(configHome, "dconf"));
        File.WriteAllText(Path.Combine(configHome, "dconf", "user"), "real=false\n");

        var startInfo = new ProcessStartInfo("bash")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add(Path.Combine(STUBS, "tiler"));
        startInfo.Environment["PATH"] = STUBS + ":" + Environment.GetEnvironmentVariable("PATH");
        startInfo.Environment["XDG_CONFIG_HOME"] = configHome;
        startInfo.Environment["TMPDIR"] = Directory.CreateDirectory(Path.Combine(_root, "tmp")).FullName;
        startInfo.Environment["STUB_STATE"] = state;
        startInfo.Environment["STUB_DCONF_ROOT"] = Directory.CreateDirectory(Path.Combine(_root, "dconf")).FullName;
        if (leak)
        {
            startInfo.Environment["STUB_DCONF_LEAK"] = "1";
        }

        if (guiWarning)
        {
            startInfo.Environment["STUB_GUI_WARNING"] = "1";
        }

        if (rssSamples is not null)
        {
            startInfo.Environment["TL506_RSS_SAMPLES"] = rssSamples;
        }

        using var process = Process.Start(startInfo)!;
        // Both streams are read together: a full stderr pipe would stall the script.
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
