using Xunit;

namespace Tiler.X11.Tests;

/// <summary>
/// `tiler doctor` as a keybinding sees it: the report on stdout, stderr empty, exit 0 when every row
/// is ok and 7 when one is red. The display is a private Xvfb so the monitor rows are real.
/// </summary>
public sealed class DoctorCliTests
{
    [XvfbFact]
    public void AllGreenOnXvfbExitsZeroWithTheReportOnStdout()
    {
        using var server = XvfbServer.Start(1280, 1024);

        var run = Run(server, "doctor");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StandardError);
        Assert.Contains("ok   session x11", run.StandardOutput);
        Assert.Contains("ok   backend x11 (RANDR", run.StandardOutput);
        Assert.Contains("ok   monitor ", run.StandardOutput);
        Assert.Contains("work 1280x1024 at 0,0", run.StandardOutput);
        Assert.DoesNotContain("red  ", run.StandardOutput);
    }

    [XvfbFact]
    public void TwoRunsProduceIdenticalOutput()
    {
        using var server = XvfbServer.Start(1280, 1024);

        Assert.Equal(Run(server, "doctor").StandardOutput, Run(server, "doctor").StandardOutput);
    }

    [Fact]
    public void NoDisplayExitsSevenWithARedBackendLine()
    {
        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = null, ["XDG_SESSION_TYPE"] = "x11" },
            "doctor");

        Assert.Equal(7, run.ExitCode);
        Assert.Equal("", run.StandardError);
        Assert.Contains("red  backend x11: no $DISPLAY", run.StandardOutput);
        Assert.Contains("  → run tiler inside an X11 session with $DISPLAY set", run.StandardOutput);
    }

    [Fact]
    public void UnsetSessionTypeReportsARedSessionRow()
    {
        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = null, ["XDG_SESSION_TYPE"] = null },
            "doctor");

        Assert.Equal(7, run.ExitCode);
        Assert.Equal("", run.StandardError);
        Assert.StartsWith("red  session unknown", run.StandardOutput);
    }

    [Fact]
    public void ExtraArgumentsFallThroughToTheParserAndExitOne()
    {
        var run = CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = null, ["XDG_SESSION_TYPE"] = null },
            "doctor", "extra");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("", run.StandardOutput);
    }

    private static CliRunResult Run(XvfbServer server, params string[] arguments) =>
        CliRun.Run(
            new Dictionary<string, string?> { ["DISPLAY"] = server.Display, ["XDG_SESSION_TYPE"] = "x11" },
            arguments);
}
