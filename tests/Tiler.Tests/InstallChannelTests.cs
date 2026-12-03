using Xunit;

namespace Tiler.Tests;

/// <summary>
/// Install-channel detection (docs/packaging/flatpak.md): `$FLATPAK_ID` first, then `/snap/` in the
/// executable path, else the system install — and the command prefix each channel writes.
/// </summary>
public sealed class InstallChannelTests
{
    private const string FLATPAK_PATH = "/app/bin/tiler";
    private const string SNAP_PATH = "/snap/tiler/x1/usr/bin/tiler";

    [Fact]
    public void Detect_WithTheAppsFlatpakId_IsFlatpak()
    {
        var detection = InstallChannels.Detect("dev.blange.tiler", FLATPAK_PATH);

        Assert.Equal(InstallChannel.Flatpak, detection.Channel);
        Assert.Null(detection.Warning);
    }

    [Fact]
    public void Detect_WithoutAFlatpakId_InASnapPath_IsSnap()
    {
        var detection = InstallChannels.Detect(null, SNAP_PATH);

        Assert.Equal(InstallChannel.Snap, detection.Channel);
        Assert.Null(detection.Warning);
    }

    [Theory]
    [InlineData(null, "/usr/bin/tiler")]
    [InlineData("", "/usr/bin/tiler")]
    [InlineData(null, "")]
    public void Detect_WithNeitherMarker_IsSystem(string? flatpakId, string executablePath)
    {
        var detection = InstallChannels.Detect(flatpakId, executablePath);

        Assert.Equal(InstallChannel.System, detection.Channel);
        Assert.Null(detection.Warning);
    }

    [Fact]
    public void Detect_WithAForeignFlatpakId_IsSystemAndWarns()
    {
        var detection = InstallChannels.Detect("com.other.App", FLATPAK_PATH);

        Assert.Equal(InstallChannel.System, detection.Channel);
        Assert.Equal("$FLATPAK_ID=com.other.App, expected dev.blange.tiler", detection.Warning);
    }

    /// <summary>The id is the stronger marker: a snap-looking path inside a flatpak is still the flatpak.</summary>
    [Fact]
    public void Detect_WithBothMarkers_PrefersTheFlatpakId() =>
        Assert.Equal(InstallChannel.Flatpak, InstallChannels.Detect("dev.blange.tiler", SNAP_PATH).Channel);

    [Fact]
    public void CommandPrefix_NamesTheBinaryOfEachChannel()
    {
        Assert.Equal("tiler", InstallChannels.CommandPrefix(InstallChannel.System));
        Assert.Equal("flatpak run dev.blange.tiler", InstallChannels.CommandPrefix(InstallChannel.Flatpak));
        Assert.Equal("snap run tiler", InstallChannels.CommandPrefix(InstallChannel.Snap));
    }

    [Fact]
    public void IsOurCommand_AcceptsEveryChannelsTemplate()
    {
        Assert.True(InstallChannels.IsOurCommand("tiler left-half", "left-half"));
        Assert.True(InstallChannels.IsOurCommand("flatpak run dev.blange.tiler left-half", "left-half"));
        Assert.True(InstallChannels.IsOurCommand("snap run tiler left-half", "left-half"));
    }

    [Theory]
    [InlineData("my-own-script left-half")]
    [InlineData("tiler right-half")]
    [InlineData("tiler left-half --stale")]
    [InlineData("snap run tiler left-half ")]
    public void IsOurCommand_RejectsEverythingElse(string command) =>
        Assert.False(InstallChannels.IsOurCommand(command, "left-half"));
}
