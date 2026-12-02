using Tiler.Backends.Wayland;
using Tiler.Config;
using Tiler.DBus;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests;

/// <summary>
/// The upgrade half of docs/features/wayland-helper.md on a keybinding press: a helper older than
/// the embedded extension replaces itself without a question once consent exists, a newer one is
/// reported and left alone, and only a major difference is loud. The embedded version is a seam
/// here because the shipped pair (0.9.0 → 1.0.0) is a major difference, so the silent minor branch
/// would otherwise be unreachable.
/// </summary>
[Collection(HelperBusCollection.Name)]
public sealed class HelperUpgradeTests(HelperBusFixture bus) : IDisposable
{
    private const string STALE_CONTENT = "// extension.js from an earlier tiler\n";

    // 1.0.0 → 1.1.0: same major, so the upgrade may stay quiet.
    private const string EMBEDDED_MINOR_UPGRADE = "1.1.0";

    private readonly string _dataHome = Directory.CreateTempSubdirectory("tiler-upgrade-").FullName;
    private readonly FakeGSettings _configStore = new();
    private readonly FakeGSettings _shellStore = ShellStore();
    private readonly StringWriter _diagnostics = new();

    public void Dispose() => Directory.Delete(_dataHome, recursive: true);

    // The manual version bump (TL-606 is deferred) keeps two files in lockstep; this is the pin.
    [Fact]
    public void EmbeddedExtension_PinsTheCompatVersion()
    {
        Assert.Contains($"HELPER_COMPAT_VERSION = '{WaylandBackend.HELPER_COMPAT_VERSION}'", EmbeddedExtensionJs());
    }

    [Fact]
    public void Compare_OrdersVersionPartsAndRejectsUnparsableText()
    {
        Assert.Equal(VersionDirection.Older, HelperUpgrade.Compare("0.9.0", "1.0.0"));
        Assert.Equal(VersionDirection.Newer, HelperUpgrade.Compare("1.1.0", "1.0.0"));
        Assert.Equal(VersionDirection.Equal, HelperUpgrade.Compare("1.0.0", "1.0.0"));
        Assert.Null(HelperUpgrade.Compare("1.0.0-rc1", "1.0.0"));
        Assert.Null(HelperUpgrade.Compare("", "1.0.0"));
    }

    [Fact]
    public async Task NonWaylandSession_TouchesNothing()
    {
        await RunAsync(sessionType: "x11");

        Assert.Equal("", Diagnostics);
        Assert.False(Directory.Exists(ExtensionsDirectory));
    }

    [DbusFact]
    public async Task Downgrade_WarnsAndLeavesHelperUntouched()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "2.0.0";
        GiveConsent();
        var extension = InstallStaleExtension();

        await RunAsync(bus.Address);

        Assert.Equal(
            $"tiler: warning: helper version 2.0.0 is newer than this tiler ({WaylandBackend.HELPER_COMPAT_VERSION}); update tiler, helper untouched{Environment.NewLine}",
            Diagnostics);
        Assert.Equal(STALE_CONTENT, File.ReadAllText(extension));
        Assert.Empty(EnabledExtensions);
    }

    [DbusFact]
    public async Task Upgrade_ReextractOverwritesInPlaceWithoutPrompting()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "1.0.0";
        GiveConsent();
        var extension = InstallStaleExtension();

        await RunAsync(bus.Address, embedded: EMBEDDED_MINOR_UPGRADE);

        // One directory under the uuid, not a version next to it: the extract reuses the same path.
        Assert.Equal(new[] { ExtensionsDirectory }, Directory.GetDirectories(ExtensionsRoot));
        Assert.Equal(EmbeddedExtensionJs(), File.ReadAllText(extension));
        Assert.Equal(new[] { ShellExtensionsProbe.EXTENSION_ID }, EnabledExtensions);
        Assert.DoesNotContain(HelperInstall.ConsentLines[0], Diagnostics);
        Assert.DoesNotContain(HelperInstall.PROMPT, Diagnostics);
    }

    [DbusFact]
    public async Task MinorPatchUpgrade_IsSilentWithoutVerbose()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "1.0.0";
        GiveConsent();
        var extension = InstallStaleExtension();

        await RunAsync(bus.Address, embedded: EMBEDDED_MINOR_UPGRADE);

        Assert.Equal("", Diagnostics);
        Assert.Equal(EmbeddedExtensionJs(), File.ReadAllText(extension));
    }

    [DbusFact]
    public async Task MinorPatchUpgrade_WithVerbose_PrintsOneUpgradeLine()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "1.0.0";
        GiveConsent();
        InstallStaleExtension();

        await RunAsync(bus.Address, verbose: true, embedded: EMBEDDED_MINOR_UPGRADE);

        Assert.Equal(
            $"tiler: helper upgraded 1.0.0 → {EMBEDDED_MINOR_UPGRADE}{Environment.NewLine}", Diagnostics);
    }

    [DbusFact]
    public async Task MajorUpgrade_PrintsTheRestartInstruction()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "0.9.0";
        GiveConsent();
        InstallStaleExtension();

        await RunAsync(bus.Address);

        Assert.Equal(
            $"tiler: helper upgraded 0.9.0 → {WaylandBackend.HELPER_COMPAT_VERSION}; {HelperInstall.RELOAD}{Environment.NewLine}",
            Diagnostics);
    }

    [DbusFact]
    public async Task StaleHelperWithoutConsent_WarnsAndWritesNothing()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "0.9.0";
        var extension = InstallStaleExtension();

        await RunAsync(bus.Address);

        Assert.Equal(
            $"tiler: warning: helper version 0.9.0, expected {WaylandBackend.HELPER_COMPAT_VERSION}; continuing{Environment.NewLine}",
            Diagnostics);
        Assert.Equal(STALE_CONTENT, File.ReadAllText(extension));
        Assert.Empty(EnabledExtensions);
    }

    [DbusFact]
    public async Task UnparsableHelperVersion_WarnsAndWritesNothing()
    {
        await using var stub = await StubHelper.StartAsync(bus.Address);
        stub.Version = "development";
        GiveConsent();
        var extension = InstallStaleExtension();

        await RunAsync(bus.Address);

        Assert.Contains("is not a dotted version", Diagnostics);
        Assert.Equal(STALE_CONTENT, File.ReadAllText(extension));
    }

    // GNOME ships an empty enabled list: the fake has to serve one, or the first read looks like a
    // broken store.
    private static FakeGSettings ShellStore()
    {
        var store = new FakeGSettings();
        store.Values[HelperInstall.ENABLED_EXTENSIONS_KEY] = Array.Empty<string>();
        return store;
    }

    private static string EmbeddedExtensionJs()
    {
        using var embedded = typeof(HelperInstall).Assembly.GetManifestResourceStream(HelperInstall.EXTENSION_JS_RESOURCE)
            ?? throw new InvalidOperationException($"{HelperInstall.EXTENSION_JS_RESOURCE} is missing from the embedded resources");
        using var reader = new StreamReader(embedded);
        return reader.ReadToEnd();
    }

    private string ExtensionsRoot => Path.Combine(_dataHome, "gnome-shell", "extensions");

    private string ExtensionsDirectory => HelperInstall.ExtensionDirectory(_dataHome);

    private string Diagnostics => _diagnostics.ToString();

    private string[] EnabledExtensions =>
        Assert.IsType<string[]>(_shellStore.Values[HelperInstall.ENABLED_EXTENSIONS_KEY]);

    private void GiveConsent() => _configStore.Values[ConfigDefaults.HelperConsentKey] = true;

    private string InstallStaleExtension()
    {
        Directory.CreateDirectory(ExtensionsDirectory);
        var extension = Path.Combine(ExtensionsDirectory, "extension.js");
        File.WriteAllText(extension, STALE_CONTENT);
        return extension;
    }

    private Task RunAsync(string? busAddress = null, bool verbose = false,
        string embedded = WaylandBackend.HELPER_COMPAT_VERSION, string? sessionType = "wayland") =>
        HelperUpgrade.RunAsync(new UpgradeSeams
        {
            SessionType = sessionType,
            DataHome = _dataHome,
            Config = new(() => new GSettingsConfig(_configStore, TextWriter.Null)),
            Shell = new(() => _shellStore),
            BusAddress = busAddress,
            Diagnostics = _diagnostics,
            Verbose = verbose,
            EmbeddedVersion = embedded,
        });
}
