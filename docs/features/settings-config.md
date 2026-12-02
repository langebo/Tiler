# Feature: Settings & Configuration (GSettings)

Storage: a native GSettings schema, installed with the app:

- System path: `/usr/share/glib-2.0/schemas/dev.blange.tiler.gschema.xml`
- Flatpak: schema compiled into the Flatpak bundle (standard for GSettings apps).
- User data: `~/.config/dconf` (standard dconf backend), i.e. normal GSettings behavior.

## Schema `dev.blange.tiler`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `enabled-positions` | `as` | all 11 | positions whose shortcuts are registered/enabled |
| `keybinding-<position>` | `s` (11 keys, one per position) | table from keybindings.md | Accelerator string, e.g. `'<Super><Ctrl>Left'` |
| `helper-consent-given` | `b` | `false` | Wayland helper auto-install accepted (wayland-helper.md) |
| `helper-prompt-last-date` | `s` | `''` | ISO local date of the last tile-path helper prompt (once-a-day throttle; empty = never prompted) |
| `helper-uuid` | `s` | built-in uuid | the extension dir the CLI installs/enables (upgrade detection itself compares the D-Bus `Version` reply, see wayland-helper.md) |
| `log-level` | `s` | `'warn'` | `fatal|error|warn|info|debug` — stderr logging verbosity |

Deliberately **not** in v1 (post-v1, same schema): gaps/margins per edge, per-monitor
overrides, custom zone definitions, per-app rules. The schema is additive-stable: keys
are only added, never retyped.

## Access layer

```csharp
public interface IConfig {
    // reads
    IReadOnlySet<Position> EnabledPositions { get; }
    string KeybindingFor(Position p);
    bool HelperConsentGiven { get; }
    // writes (dialog / install-helper use these)
    void SetKeybinding(Position p, string accelerator);
    void SetEnabled(Position p, bool enabled);
    void SetHelperConsentGiven(bool v);
}
```

- Implementation uses `Gio.Settings` from `GirCore.Gio-2.0` 0.8.1 (community GLib-family
  bindings — same package family as the GTK4 bindings, so one dependency serves both
  config and GUI). Confirmed at TL-401 implementation: AOT publish clean on linux-x64
  (linux-arm64 via CI), missing-schema detection via `SettingsSchemaSource.Lookup`.
  Original fallback (direct D-Bus calls to `org.gnome.desktop.SettingsWritable`/dconf)
  stays unused. Decision recorded in [docs/README.md](../README.md) (decisions table).
- `wm.keybindings` (the GNOME desktop schema) is accessed the same way but treated as a
  separate, external schema — only via `KeybindingManager`.

## Semantics

- No config file on disk to hand-edit (GSettings is the storage); the dialog is the
  editing surface. `tiler doctor` prints the effective values for support.
- Missing schema (broken install) → clean error "settings schema not installed, run
  `tiler doctor`", never a crash; the CLI tiling path degrades to built-in defaults so
  **shortcuts keep working even with a broken config install**.
- XDG overrides: honored for Flatpak (dconf lives in `$XDG_CONFIG_HOME`), nothing special
  needed.

## Testing

GSettings facade is injected → unit tests: defaults, persistence round-trip,
corrupt/missing schema degradation, schema-additive-migration (old data + new key).
