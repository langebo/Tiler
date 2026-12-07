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
| Full | `<Super><Ctrl>Return` | MiddleThird | `<Super><Ctrl>R` |
| LeftHalf | `<Super><Ctrl>Left` | RightThird | `<Super><Ctrl>T` |
| MiddleHalf | `<Super><Ctrl>bracketright` | LeftTwoThirds | `<Super><Ctrl>D` |
| RightHalf | `<Super><Ctrl>Right` | RightTwoThirds | `<Super><Ctrl>F` |
| LeftThird | `<Super><Ctrl>E` | LeftQuarter | `<Super><Ctrl>bracketleft` |
| RightQuarter | `<Super><Ctrl>backslash` | | |

Defaults are **suggestions, not claims**: on first registration the app checks whether
the binding is already used by another entry — the built-in shortcut schemas
(`org.gnome.settings-daemon.plugins.media-keys`, `org.gnome.desktop.wm.keybindings`,
`org.gnome.mutter.keybindings`, `org.gnome.mutter.wayland.keybindings`,
`org.gnome.shell.keybindings`) or another custom entry. Conflicts are skipped and
surfaced in the dialog/doctor, never overwritten.

The table is chosen so a stock GNOME 45+ session owns none of it — Super+Ctrl
everything, brackets for the middle/quarter slots — so a first run installs all 11
cleanly. The conflict machinery remains: anything the *user* has rebound still wins
over our default.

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
- **Idempotent:** running `EnsureAll()` any number of times converges to the same state. An entry
  whose path fell out of `custom-keybindings` while its `command` still lives (the signature a
  stale read leaves behind) is **re-listed** there, not rejected — `tiler doctor
  --install-keybindings` is the command that repairs that state, so it must not refuse it.
- **Stale-list guard (dialog edits only):** `SetBinding()` refuses a read that misses a Tiler path
  whose `command` still lives — typed `KeybindingListUnreadable`, nothing written, the dialog says
  "could not read your shortcuts; nothing was changed". It is the one path a user edit could
  corrupt; the repair commands above heal the same state.
- **Exit codes:** `tiler doctor --install-keybindings` / `--remove-keybindings` exit 0 whenever the
  write happened, and 7 only when the media-keys schema is missing (cli.md ## Exit codes) — that
  session cannot register shortcuts at all, so there is nothing to converge.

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
