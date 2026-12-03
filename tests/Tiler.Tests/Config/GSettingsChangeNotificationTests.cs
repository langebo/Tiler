using Tiler.Config;
using Tiler.Engine;
using Tiler.Tests.Config;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// The refresh trigger from docs/features/settings-dialog.md § Behavior: while the dialog is open it
/// hears about a key written under the schema, whichever process wrote it.
/// </summary>
public sealed class GSettingsChangeNotificationTests
{
    private readonly FakeGSettings _store = new();

    [Fact]
    public void AWrite_ReachesTheConfigLayerAsThatKeysName()
    {
        var config = new GSettingsConfig(_store, TextWriter.Null);
        var changed = new List<string>();
        config.KeyChanged += changed.Add;

        config.SetKeybinding(Position.Full, "<Super>F5");
        config.SetEnabled(Position.RightHalf, enabled: false);

        Assert.Equal([ConfigDefaults.KeyName(Position.Full), ConfigDefaults.EnabledPositionsKey], changed);
    }
}
