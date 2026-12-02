# Feature: App-Managed Keybindings

Mechanism (GNOME): custom shortcuts live in two places —
`org.gnome.settings-daemon.plugins.media-keys`, key `custom-keybindings` (an `as` of
entry **paths**), plus the relocatable
`org.gnome.settings-daemon.plugins.media-keys.custom-keybinding` schema instantiated once
per path (`binding`, `command`, `name`; there is no `find-words` key). GNOME evaluates
these shell-side and runs `command` in the user session. This is the Rectangle-on-macOS
pattern; the shortcuts are GNOME custom shortcuts, fully managed by the app — that is the
v1 decision, and no third-party extension is involved.

The manager touches nothing but its own paths:
`/org/gnome/settings-daemon/plugins/custom-keybindings/tiler-<position>/` for every
position, with entry `name` = `tiler-<position>` (e.g. `tiler-left-half`). The app's
defaults and the user's own shortcuts therefore never share a path, and no entry of
another application is read or written except to check whether an accelerator is taken.

## Entries

One entry per position: `name` = `tiler-<position-lowercase>` (e.g. `tiler-left-half`) at
the fixed path above. `command` = channel-specific binary invocation (see cli.md) +
position name.

## Default bindings (v1)

| Position | Default | Position | Default |
|---|---|---|---|
| Full | `<Super>Return` | MiddleThird | `''` |
| LeftHalf | `<Super>Left` | RightThird | `<Super>3` |
| MiddleHalf | `''` | LeftTwoThirds | `<Super><Ctrl>Left` |
| RightHalf | `<Super>Right` | RightTwoThirds | `<Super><Ctrl>Right` |
| LeftThird | `<Super>1` | LeftQuarter | `<Super><Alt>Left` |
| RightQuarter | `<Super><Alt>Right` | | |

Defaults are **suggestions, not claims**: on first registration the app checks whether
the binding is already used by another entry — the built-in shortcut schemas
(`org.gnome.settings-daemon.plugins.media-keys`, `org.gnome.desktop.wm.keybindings`,
`org.gnome.mutter.keybindings`, `org.gnome.mutter.wayland.keybindings`,
`org.gnome.shell.keybindings`) or another custom entry. Conflicts are skipped and
surfaced in the dialog/doctor, never overwritten. Positions whose default is `''` are
registered unbound, so the dialog can assign one later.

On stock GNOME 45+ that means half the table is skipped until the user clears the
built-in: `<Super>Left`/`Right` (mutter tiling), `<Super>1`/`3` (shell app switching) and
`<Super><Alt>Left`/`Right` (workspace switching) are already owned by the desktop.

## Lifecycle (KeybindingManager)

- **Install/first run:** `EnsureAll()` — for each position whose path is not yet in
  `custom-keybindings`, append the path and create its entry with the default binding +
  command. Existing entries are **never rewritten** (repair-only: if an entry we own
  exists but its `command` no longer matches our expected template — e.g. after a channel
  change — update just `command`, keep the user's `binding`).
- **Per-position disable:** the dialog writes an empty `<Super>`-free binding (`''`)
  rather than removing the entry (preserves state, trivially re-enableable).
- **Uninstall:** `RemoveAll()` deletes exactly the entries whose path is ours and whose
  `command` matches our template; anything else is untouched. Offered as
  `tiler doctor --remove-keybindings` (and post-v1: an uninstall script).
- **Idempotent:** running `EnsureAll()` any number of times converges to the same state.

## Semantics & limits (honest)

- Keybindings only fire when a *normal* window has focus; on overview/lock screen they
  do not (GNOME behavior) — documented in the dialog.
- Custom keybindings work the same on any session type (shell feature,
  session-agnostic) — no extra permission needed. The helper extension is only required
  for the *move* itself.
- These are GNOME-specific. KDE/XFCE/Cinnamon support (post-v1) replaces this component
  with a DE-specific implementation behind the same `IKeybindingManager` interface.

## Testing

`KeybindingManager` takes an injected store facade (`IKeybindingStore`) → unit tests
cover: first-run create, no-clobber of user edits, command repair on channel change,
conflict skip, disable/enable, removal-only-ours, and repeat-install convergence. No live
GNOME needed.
