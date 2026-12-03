namespace Tiler;

/// <summary>How this copy of tiler was installed; it decides the command a shortcut runs.</summary>
internal enum InstallChannel
{
    System,
    Flatpak,
    Snap,
}

/// <param name="Warning">Set when the environment disagreed with the detected channel; doctor's row only.</param>
internal sealed record InstallChannelDetection(InstallChannel Channel, string? Warning = null);

/// <summary>
/// Install-channel detection from docs/packaging/flatpak.md: `$FLATPAK_ID` decides the Flatpak
/// case, `/snap/` in the executable path the snap case, everything else is a system install. The
/// environment is a parameter, so the tests pin the mapping without touching the process.
/// </summary>
internal static class InstallChannels
{
    internal const string FLATPAK_APP_ID = "dev.blange.tiler";

    /// <summary>
    /// Production detection. `Environment.ProcessPath` is null in unusual hosts, which can only
    /// mean a system install — the shortcuts then still name a binary that exists.
    /// </summary>
    internal static InstallChannelDetection Detect() =>
        Detect(Environment.GetEnvironmentVariable("FLATPAK_ID"), Environment.ProcessPath ?? "");

    internal static InstallChannelDetection Detect(string? flatpakId, string executablePath)
    {
        if (!string.IsNullOrEmpty(flatpakId))
        {
            return flatpakId == FLATPAK_APP_ID
                ? new InstallChannelDetection(InstallChannel.Flatpak)
                : new InstallChannelDetection(InstallChannel.System,
                    $"$FLATPAK_ID={flatpakId}, expected {FLATPAK_APP_ID}");
        }

        return executablePath.Contains("/snap/", StringComparison.Ordinal)
            ? new InstallChannelDetection(InstallChannel.Snap)
            : new InstallChannelDetection(InstallChannel.System);
    }

    /// <summary>The binary invocation every command line of that channel starts with.</summary>
    internal static string CommandPrefix(InstallChannel channel) => channel switch
    {
        InstallChannel.Flatpak => $"flatpak run {FLATPAK_APP_ID}",
        InstallChannel.Snap => "snap run tiler",
        _ => "tiler",
    };

    /// <summary>
    /// Matches any channel's template, not only the running one: `--remove-keybindings` must still
    /// remove what an install of the other channel created before the switch.
    /// </summary>
    internal static bool IsOurCommand(string command, string token) =>
        Enum.GetValues<InstallChannel>().Any(channel => command == $"{CommandPrefix(channel)} {token}");
}
