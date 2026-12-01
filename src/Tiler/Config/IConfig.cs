using Tiler.Engine;

namespace Tiler.Config;

/// <summary>Verbatim from docs/features/settings-config.md ## Access layer.</summary>
public interface IConfig
{
    // reads
    IReadOnlySet<Position> EnabledPositions { get; }
    string KeybindingFor(Position p);
    bool HelperConsentGiven { get; }
    // writes (dialog / install-helper use these)
    void SetKeybinding(Position p, string accelerator);
    void SetEnabled(Position p, bool enabled);
    void SetHelperConsentGiven(bool v);
}
