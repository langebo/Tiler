using Tiler.Config;
using Tiler.DBus;
using Tiler.Gui;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests.Gui;

/// <summary>
/// The Helper frame's decisions (docs/features/settings-dialog.md § Dialog scope 3): who sees the
/// frame, which verdict it paints, when the explainer shows, and what an install or uninstall
/// produced. Every seam is a fake, so these are the CLI's own install path with nothing prompting;
/// only the two verify paths need a bus.
/// </summary>
[Collection(HelperBusCollection.Name)]
public sealed class HelperControllerTests(HelperBusFixture bus) : IDisposable
{
    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-helper-gui-").FullName;
    private readonly FakeGSettings _configStore = new();
    private readonly FakeGSettings _shellStore = ShellStore();

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    // GNOME ships an empty enabled list: the fake has to serve one, or the first read looks like a
    // broken store (the same setup HelperInstallerTests needs).
    private static FakeGSettings ShellStore()
    {
        var store = new FakeGSettings();
        store.Values[HelperInstall.ENABLED_EXTENSIONS_KEY] = Array.Empty<string>();
        return store;
    }

    private string InstalledDirectory => HelperInstall.ExtensionDirectory(_dataHome);

    [Fact]
    public void Visible_FalseForX11AndUnknown_TrueForWayland()
    {
        Assert.True(HelperController.Visible("wayland"));
        Assert.False(HelperController.Visible("x11"));
        Assert.False(HelperController.Visible(null));
    }

    [Fact]
    public void Status_ComposesFromDoctorHelperRows()
    {
        DoctorRow[] rows =
        [
            new(Subsystem.Session, DoctorSeverity.Green, "session wayland"),
            new(Subsystem.Helper, DoctorSeverity.Green, "helper 1.0.0"),
            new(Subsystem.Helper, DoctorSeverity.Red, "helper not installed",
                "run `tiler install-helper`; after install a shell restart may be required"),
        ];

        var row = HelperController.Compose(rows);

        Assert.Equal(nameof(Subsystem.Helper), row.Label);
        Assert.Equal(DoctorSeverity.Red, row.Severity);
        Assert.Equal("helper not installed", row.Detail);
        Assert.StartsWith("run `tiler install-helper`", row.Tooltip);
    }

    [Fact]
    public void Explainer_ShownOnlyWhileConsentNotGiven()
    {
        var controller = Controller();
        var changed = new List<string>();
        _configStore.KeyChanged += changed.Add;

        Assert.True(controller.ShowExplainer);

        Config().SetHelperConsentGiven(true);

        // The frame repaints the explainer off exactly this event, whichever process wrote the key.
        Assert.Contains(ConfigDefaults.HelperConsentKey, changed);
        Assert.False(controller.ShowExplainer);
    }

    [Fact]
    public void Explainer_AtMostFiveLinesAndStatesNoNetworkNoInputNoShellCommands()
    {
        var text = string.Join("\n", HelperController.ExplainerLines);

        Assert.True(HelperController.ExplainerLines.Count <= 5, "the explainer must fit on one screen");
        Assert.Contains("move, resize and close any window", text);
        Assert.Contains("no input", text);
        Assert.Contains("no network connections", text);
        Assert.Contains("no shell commands", text);
        Assert.Contains("source", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("github.com/langebo/Tiler", HelperController.REPO_URL);
    }

    [Fact]
    public async Task Install_YesSeamIsTheDialogConsent_NoPromptInputNeverRead()
    {
        // An empty reader answers "no": had the install read it, the run would decline and exit 0.
        var result = await Controller(input: "").InstallAsync();

        Assert.Equal(3, result.Exit); // no bus in this seam, so the verify step times out
        Assert.DoesNotContain(result.Lines, line => line.Contains(HelperInstall.PROMPT));
        Assert.True(Config().HelperConsentGiven);
        Assert.True(Directory.Exists(InstalledDirectory));
    }

    [Fact]
    public async Task Install_AfterConsentGiven_NeverAsksAgain()
    {
        Config().SetHelperConsentGiven(true);

        var result = await Controller(input: "n\n").InstallAsync();

        Assert.Equal(3, result.Exit);
        Assert.DoesNotContain(result.Lines, line => line.Contains(HelperInstall.PROMPT));
        Assert.DoesNotContain(HelperInstall.DECLINED, result.Lines);
        Assert.True(Directory.Exists(InstalledDirectory));
    }

    [Fact]
    public async Task Install_Timeout_MapsToRestartInstruction()
    {
        var result = await Controller().InstallAsync();

        Assert.Equal(3, result.Exit);
        Assert.True(result.RestartNeeded);
        Assert.Contains("log out and back in", HelperController.RESTART_INSTRUCTION);
        Assert.Contains(result.Lines, line => line.Contains("log out and back in", StringComparison.Ordinal));
    }

    [DbusFact]
    public async Task Install_Running_MapsToSuccessNoRestartBlock()
    {
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var result = await Controller(busAddress: bus.Address).InstallAsync();

        Assert.Equal(0, result.Exit);
        Assert.False(result.RestartNeeded);
        Assert.Contains(result.Lines, line => line.Contains(HelperInstall.INSTALLED));
    }

    [DbusFact]
    public async Task Progress_DelaySeamReportsElapsed()
    {
        // A bus with no helper on it: the verify loop polls until its 10 s budget is gone.
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        var seen = new List<TimeSpan>();

        var result = await Controller(busAddress: bus.Address).InstallAsync(seen.Add);

        Assert.Equal(3, result.Exit);
        Assert.Equal(TimeSpan.FromMilliseconds(500), seen[0]);
        Assert.Equal(TimeSpan.FromSeconds(10), seen[^1]);
        Assert.True(seen.SequenceEqual(seen.Order()), "each poll must report a later elapsed time");
    }

    [Fact]
    public async Task Remove_KeepsConsentRecord()
    {
        Config().SetHelperConsentGiven(true);
        await Controller().InstallAsync();

        var result = await Controller().RemoveAsync();

        Assert.Equal(0, result.Exit);
        Assert.Contains(result.Lines, line => line.Contains(HelperInstall.REMOVED));
        Assert.False(Directory.Exists(InstalledDirectory));
        Assert.True(Config().HelperConsentGiven);
    }

    [Fact]
    public async Task Remove_NothingInstalledStillExitsZero()
    {
        var result = await Controller().RemoveAsync();

        Assert.Equal(0, result.Exit);
        Assert.Contains(result.Lines, line => line.Contains(HelperInstall.NOTHING_TO_REMOVE));
        Assert.False(result.RestartNeeded);
    }

    private GSettingsConfig Config() => new(_configStore, TextWriter.Null);

    private HelperController Controller(string? sessionType = "wayland", string? busAddress = null,
        string input = "") =>
        new(Config(), () => new HelperInstallSeams
        {
            SessionType = sessionType,
            DataHome = _dataHome,
            Config = new(Config),
            Shell = new(() => _shellStore),
            BusAddress = busAddress,
            Input = new StringReader(input),
            // The poll's 10 s budget would be 20 real sleeps; the seam makes it 20 round trips.
            Delay = _ => Task.CompletedTask,
            ShellBusName = StubExtensionsManager.BUS_NAME,
        });
}
