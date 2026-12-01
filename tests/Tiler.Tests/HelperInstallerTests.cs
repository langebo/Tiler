using System.Text.Json;
using Tiler.Backends;
using Tiler.Config;
using Tiler.DBus;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// `tiler install-helper` from docs/features/wayland-helper.md steps 1-7: consent asked once, the
/// embedded extension extracted into the XDG data dir, the `enabled-extensions` entry plus the
/// verify poll, and `--remove` as the mirror image that keeps the consent record. Every seam is a
/// fake; only the verify paths use a bus.
/// </summary>
[Collection(HelperBusCollection.Name)]
public sealed class HelperInstallerTests(HelperBusFixture bus) : IDisposable
{
    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-install-").FullName;
    private readonly FakeGSettings _configStore = new();
    private readonly FakeGSettings _shellStore = ShellStore();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    // GNOME ships an empty enabled list: the fake has to serve one, or the first read looks like a
    // broken store.
    private static FakeGSettings ShellStore()
    {
        var store = new FakeGSettings();
        store.Values[HelperInstall.ENABLED_EXTENSIONS_KEY] = Array.Empty<string>();
        return store;
    }

    private string InstalledDirectory => HelperInstall.ExtensionDirectory(_dataHome);

    private string Output => _output.ToString();

    private string[] EnabledExtensions => Assert.IsType<string[]>(_shellStore.Values[HelperInstall.ENABLED_EXTENSIONS_KEY]);

    [Fact]
    public void ConsentText_IsAtMostSixLinesAndNamesEveryAction()
    {
        var text = string.Join("\n", HelperInstall.ConsentLines);

        Assert.True(HelperInstall.ConsentLines.Count <= 6, "the consent question must fit on one screen");
        Assert.Contains("~/.local/share/gnome-shell/extensions/tiler@blange.dev", text);
        Assert.Contains("enabled GNOME extensions", text);
        Assert.Contains("move, resize and close any window", text);
        Assert.Contains("no input", text);
        Assert.Contains("no network connections", text);
        Assert.Contains("no shell commands", text);

        foreach (var jargon in new[] { "D-Bus", "dconf", "schema", "GSettings", "uuid" })
        {
            Assert.DoesNotContain(jargon, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ExtensionFiles_AreEmbeddedUnderThePinnedNames()
    {
        var resources = typeof(HelperInstall).Assembly.GetManifestResourceNames();

        Assert.Contains(HelperInstall.EXTENSION_JS_RESOURCE, resources);
        Assert.Contains(HelperInstall.METADATA_JSON_RESOURCE, resources);
    }

    [Fact]
    public async Task Install_ExtractsTheEmbeddedExtensionAndStampsTheUuid()
    {
        var exitCode = await RunAsync(yes: true);

        // No bus in this seam, so the verify step times out; the install itself did happen.
        Assert.Equal(3, exitCode);
        var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(InstalledDirectory, "metadata.json")));
        Assert.Equal(ShellExtensionsProbe.EXTENSION_ID, metadata.RootElement.GetProperty("uuid").GetString());
        Assert.NotEmpty(File.ReadAllText(Path.Combine(InstalledDirectory, "extension.js")));
        Assert.Equal(ConfigDefaults.HelperUuid, Assert.IsType<string>(_configStore.Values[ConfigDefaults.HelperUuidKey]));
        Assert.Equal(new[] { ShellExtensionsProbe.EXTENSION_ID }, EnabledExtensions);
    }

    [DbusFact]
    public async Task ConsentPrompt_IsShownOnceThenNeverAgain()
    {
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);

        var first = await RunAsync(input: "y\n", busAddress: bus.Address);
        var second = await RunAsync(busAddress: bus.Address);

        Assert.Equal(0, first);
        Assert.Equal(0, second);
        Assert.Contains(HelperInstall.ConsentLines[0], Output);
        Assert.Equal(1, PromptCount());
        Assert.Contains(HelperInstall.INSTALLED, Output);
        Assert.True(new GSettingsConfig(_configStore, TextWriter.Null).HelperConsentGiven);
    }

    [Fact]
    public async Task Yes_RecordsConsentWithoutPrompting()
    {
        await RunAsync(yes: true);

        Assert.Equal(0, PromptCount());
        Assert.True(new GSettingsConfig(_configStore, TextWriter.Null).HelperConsentGiven);
        Assert.True(Directory.Exists(InstalledDirectory));
    }

    [Fact]
    public async Task DeclinedConsent_ExitsZeroAndWritesNothing()
    {
        var exitCode = await RunAsync(input: "n\n");

        Assert.Equal(0, exitCode);
        Assert.Contains(HelperInstall.DECLINED, Output);
        Assert.Empty(_configStore.Values);
        Assert.False(Directory.Exists(InstalledDirectory));
        Assert.Empty(EnabledExtensions);
    }

    [Fact]
    public async Task NoTerminalAndNoYesFlag_ExitsOneWithTheFlagAndWritesNothing()
    {
        var exitCode = await RunAsync(interactive: false);

        Assert.Equal(1, exitCode);
        Assert.Equal($"tiler: {HelperInstall.NO_TTY}{Environment.NewLine}", _error.ToString());
        Assert.Empty(_configStore.Values);
        Assert.False(Directory.Exists(InstalledDirectory));
        Assert.Empty(EnabledExtensions);
    }

    [Fact]
    public async Task NonWaylandSession_SaysNotNeededAndWritesNothing()
    {
        var exitCode = await RunAsync(sessionType: "x11", input: "y\n");

        Assert.Equal(0, exitCode);
        Assert.Contains("not needed here", Output);
        Assert.Empty(_configStore.Values);
        Assert.False(Directory.Exists(InstalledDirectory));
        Assert.Empty(EnabledExtensions);
    }

    [Fact]
    public async Task EnabledExtensions_AddsTheUuidOnceAndKeepsForeignEntries()
    {
        _shellStore.Values[HelperInstall.ENABLED_EXTENSIONS_KEY] = new[] { "other@example.com" };

        await RunAsync(yes: true);
        await RunAsync(yes: true);

        Assert.Equal(new[] { "other@example.com", ShellExtensionsProbe.EXTENSION_ID }, EnabledExtensions);
    }

    [Fact]
    public async Task ShellSchemaMissing_ReportsTheFailureInsteadOfThrowing()
    {
        var exitCode = await RunAsync(yes: true, shell: new FakeGSettings { SchemaInstalled = false });

        Assert.Equal(3, exitCode);
        Assert.Contains(HelperInstall.ENABLE_FAILED, _error.ToString());
    }

    [DbusFact]
    public async Task VerifyTimeout_PrintsTheReloadInstructionAndExitsThree()
    {
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);

        var exitCode = await RunAsync(yes: true, busAddress: bus.Address);

        Assert.Equal(3, exitCode);
        Assert.Contains("log out and back in", _error.ToString());
        Assert.Contains(HelperInstall.RELOAD, _error.ToString());
        Assert.DoesNotContain(HelperInstall.INSTALLED, Output);
        // Best-effort, but the manager was asked: a freshly copied extension still needs the scan.
        Assert.Contains("EnableExtension", manager.ExtensionCalls);
    }

    [DbusFact]
    public async Task Uninstall_RemovesTheDirectoryAndTheEntryButKeepsConsent()
    {
        await using var manager = await StubExtensionsManager.StartAsync(bus.Address);
        await using var helper = await StubHelper.StartAsync(bus.Address);
        _shellStore.Values[HelperInstall.ENABLED_EXTENSIONS_KEY] =
            new[] { "other@example.com", ShellExtensionsProbe.EXTENSION_ID };
        await RunAsync(yes: true, busAddress: bus.Address);

        var exitCode = await RunAsync(remove: true, busAddress: bus.Address);

        Assert.Equal(0, exitCode);
        Assert.Contains(HelperInstall.REMOVED, Output);
        Assert.False(Directory.Exists(InstalledDirectory));
        Assert.Equal(new[] { "other@example.com" }, EnabledExtensions);
        Assert.Contains("DisableExtension", manager.ExtensionCalls);
        Assert.True(new GSettingsConfig(_configStore, TextWriter.Null).HelperConsentGiven);
    }

    [Fact]
    public async Task ReinstallAfterUninstall_DoesNotPrompt()
    {
        _configStore.Values[ConfigDefaults.HelperConsentKey] = true;

        await RunAsync(remove: true);

        var exitCode = await RunAsync(input: string.Empty);

        Assert.Equal(3, exitCode);
        Assert.Equal(0, PromptCount());
        Assert.True(Directory.Exists(InstalledDirectory));
    }

    [Fact]
    public async Task RemoveWithoutAnInstall_SaysThereIsNothingToRemove()
    {
        var exitCode = await RunAsync(remove: true);

        Assert.Equal(0, exitCode);
        Assert.Contains(HelperInstall.NOTHING_TO_REMOVE, Output);
    }

    [Fact]
    public void Flags_ParseIntoYesAndRemove()
    {
        Assert.Null(HelperInstall.TryParse(["--yes"], out var yes, out var remove));
        Assert.True(yes);
        Assert.False(remove);
    }

    [Fact]
    public void YesAndRemoveTogether_OrAnUnknownFlag_IsBadUsage()
    {
        Assert.Contains("cannot be combined", HelperInstall.TryParse(["--yes", "--remove"], out _, out _));
        Assert.Contains("--force", HelperInstall.TryParse(["--force"], out _, out _));
    }

    private int PromptCount() => Output.Split(HelperInstall.PROMPT).Length - 1;

    private Task<int> RunAsync(string? sessionType = "wayland", string input = "", bool interactive = true,
        bool yes = false, bool remove = false, string? busAddress = null, FakeGSettings? shell = null) =>
        HelperInstall.RunAsync(new HelperInstallSeams
        {
            SessionType = sessionType,
            DataHome = _dataHome,
            Config = new(() => new GSettingsConfig(_configStore, TextWriter.Null)),
            Shell = new(() => shell ?? _shellStore),
            BusAddress = busAddress,
            Interactive = interactive,
            Yes = yes,
            Remove = remove,
            Input = new StringReader(input),
            Output = _output,
            Error = _error,
            // The poll's 10 s budget would be 20 real sleeps; the seam makes it 20 round trips.
            Delay = _ => Task.CompletedTask,
            ShellBusName = StubExtensionsManager.BUS_NAME,
        });
}
