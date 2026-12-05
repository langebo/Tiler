using Tiler.Backends;
using Tiler.Config;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// The About frame's *Copy doctor output* text: <see cref="Doctor.RenderReport"/> has to return exactly
/// the bytes `tiler doctor` prints for the same rows, trailing newline included. An x11 session keeps
/// the fixture off the bus, so the report is pure.
/// </summary>
public sealed class DoctorReportRenderTests : IDisposable
{
    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-doctor-render-").FullName;

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    [Fact]
    public async Task RenderReport_IsByteIdenticalToTheCliOutput()
    {
        var backends = new BackendFactory(wayland: () => new FakeBackend());
        var config = new GSettingsConfig(new FakeGSettings(), new StringWriter());
        Func<IKeybindingStore?> keybindings = () => new FakeKeybindingStore();

        var cliOutput = new StringWriter();
        var exitCode = await Doctor.RunAsync(backends, "x11", null, _dataHome, cliOutput, config, keybindings);
        var rows = await Doctor.GatherAsync(backends, "x11", null, _dataHome, cliOutput, config, keybindings);
        var rendered = Doctor.RenderReport(rows);

        // 7: the x11 row is red. The report carries both plain and remediated rows.
        Assert.Equal(7, exitCode);
        Assert.Contains("\n  → ", cliOutput.ToString());
        Assert.Equal(cliOutput.ToString(), rendered);
        Assert.EndsWith(Environment.NewLine, rendered);
    }
}
