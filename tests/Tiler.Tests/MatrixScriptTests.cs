using System.Diagnostics;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// Skips when the host has no `bash`: the matrix runner is a shell script (the DbusFact pattern,
/// xunit 2 has no runtime skip).
/// </summary>
public sealed class BashFactAttribute : FactAttribute
{
    public BashFactAttribute()
    {
        Skip = HelperBus.FindOnPath("bash") is null ? "no `bash` on PATH" : null;
    }
}

/// <summary>
/// `packaging/gnome-matrix.sh`: the fixed sequence and the verdict it writes. Real GNOME sessions
/// are the only place the numbers come from (AGENTS.md), so what is pinned here is the script's own
/// logic — against stub `tiler`, `gdbus`, `gnome-extensions` and window commands on PATH.
/// </summary>
public sealed class MatrixScriptTests : IDisposable
{
    private static readonly string STUBS = Path.Combine(AppContext.BaseDirectory, "MatrixStubs");

    // The steps the issue's sequence produces, in order; `position/<name>` repeats for the 11
    // names in src/Tiler/MoveOptions.cs.
    private static readonly string[] EXPECTED_STEPS =
    [
        "session", "install", "doctor", "window",
        "position/full", "position/left-half", "position/middle-half", "position/right-half",
        "position/left-third", "position/middle-third", "position/right-third",
        "position/left-two-thirds", "position/right-two-thirds",
        "position/left-quarter", "position/right-quarter",
        "bar-exclusion", "lifecycle-disable", "lifecycle-disabled-tile",
        "lifecycle-disabled-doctor", "lifecycle-enable", "lifecycle-doctor", "remove",
    ];

    private readonly string _root = Directory.CreateTempSubdirectory("tiler-matrix-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [BashFact]
    public async Task EveryStepGreen_WritesAResultFileWithAllSteps()
    {
        var run = await RunAsync(failPosition: null);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("\"passed\": true", run.Result);
        Assert.Contains("\"failedStep\": null", run.Result);
        foreach (var step in EXPECTED_STEPS)
        {
            Assert.Contains($"\"name\":\"{step}\",\"status\":\"ok\"", run.Result);
        }

        // The operator pastes the printed row into packaging/gnome-matrix.md.
        Assert.Contains("| GNOME ", run.Output);
    }

    [BashFact]
    public async Task WrongGeometry_RecordsTheFailedStepAndStops()
    {
        var run = await RunAsync(failPosition: "left-half");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("\"passed\": false", run.Result);
        Assert.Contains("\"failedStep\": \"position/left-half\"", run.Result);
        Assert.Contains("\"name\":\"position/left-half\",\"status\":\"failed\"", run.Result);
        Assert.DoesNotContain("\"name\":\"bar-exclusion\"", run.Result);
    }

    [BashFact]
    public async Task InstallRefusedByTheShell_RecordsTheInstallStepWithTilersCause()
    {
        // `install-helper --yes` also exits 3 when `org.gnome.shell` is not writable: a relogin
        // never fixes that, so the run must fail with tiler's own words instead of the relogin hint.
        var run = await RunAsync(failPosition: null, helperInstalled: false, installError: "settings");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("\"failedStep\": \"install\"", run.Result);
        Assert.Contains("settings are not writable here", run.Output);
        Assert.DoesNotContain("log out and back in, then run this script again", run.Output);
    }

    [BashFact]
    public async Task InstallNeedingRelogin_ExitsThreeAndWritesNoResultFile()
    {
        // The resumable state: nothing was verified, so nothing may look like a verdict.
        var run = await RunAsync(failPosition: null, helperInstalled: false, installError: "relogin");

        Assert.Equal(3, run.ExitCode);
        Assert.Contains("log out and back in, then run this script again", run.Output);
        Assert.Contains("shell restart required", run.Output);
        Assert.Equal("", run.Result);
    }

    private async Task<(int ExitCode, string Output, string Result)> RunAsync(string? failPosition,
        bool helperInstalled = true, string? installError = null)
    {
        // The script writes its results next to itself, so a copy under the temp root keeps the
        // worktree clean; the copy is the repo file, a content item of this project.
        var packaging = Directory.CreateDirectory(Path.Combine(_root, "packaging")).FullName;
        var script = Path.Combine(packaging, "gnome-matrix.sh");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "MatrixScript", "gnome-matrix.sh"), script);

        // The copy carries git's executable bit; the stubs are on PATH, not invoked through bash.
        var state = Directory.CreateDirectory(Path.Combine(_root, "state")).FullName;
        if (helperInstalled)
        {
            File.WriteAllText(Path.Combine(state, "enabled"), "");
        }

        File.WriteAllText(Path.Combine(state, "rect"), "0 32 1920 1048\n");

        var startInfo = new ProcessStartInfo("bash")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(script);
        startInfo.Environment["PATH"] = STUBS + ":" + Environment.GetEnvironmentVariable("PATH");
        startInfo.Environment["XDG_SESSION_TYPE"] = "wayland";
        startInfo.Environment["XDG_CURRENT_DESKTOP"] = "GNOME";
        startInfo.Environment["WINDOW_CMD"] = Path.Combine(STUBS, "window");
        startInfo.Environment["STUB_STATE"] = state;
        if (failPosition is not null)
        {
            startInfo.Environment["STUB_FAIL_POSITION"] = failPosition;
        }

        if (installError is not null)
        {
            startInfo.Environment["STUB_INSTALL_ERROR"] = installError;
        }

        using var process = Process.Start(startInfo)!;
        // Both streams are read together: a full stderr pipe would stall the script.
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await stdout + await stderr;

        var results = Directory.Exists(Path.Combine(packaging, "matrix-results"))
            ? Directory.GetFiles(Path.Combine(packaging, "matrix-results"), "*.json")
            : [];
        return (process.ExitCode, output, results.Length == 0 ? "" : File.ReadAllText(Assert.Single(results)));
    }
}
