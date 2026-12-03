# Feature: CLI

The CLI is the primary interface — keybindings invoke it, scripts can too. It stays a
fast, stateless, single-invocation tool.

## Usage

```
tiler <position> [options]
tiler gui [options]
tiler install-helper [--yes | --remove]
tiler doctor [--install-keybindings | --remove-keybindings]
```

`<position>`: one of the 11 names in features/window-positions.md (case-insensitive).

## Options (v1)

| Option | Applies to | Meaning |
|---|---|---|
| `--verbose` | all | stderr diagnostics (backend chosen, monitor rect, applied rect) |
| `--dry-run` | position | resolve and log the target rect, apply no window move (the helper-upgrade check on the start path still runs) |
| `--yes` | install-helper | skip the consent question (unattended installs) |
| `--remove` | install-helper | uninstall: remove the extension and its `enabled-extensions` entry, keep the consent record |
| `--install-keybindings` | doctor | register the position shortcuts as GNOME custom shortcuts (idempotent; a default already in use is skipped, never stolen) |
| `--remove-keybindings` | doctor | remove only what tiler registered, matched on its own path and command template |
| `--gui` | — | alias for `tiler gui` |

Post-v1: `--monitor <n|name>` (cross-monitor targeting), `--window <title-regex>`
(act on a non-focused window).

## Exit codes

| Code | Meaning |
|---|---|
| 0 | success (or idempotent no-op) |
| 1 | bad usage / unknown position (parser error) |
| 2 | no focused window (e.g. overview open, lock screen) |
| 3 | backend unavailable (helper extension not active on Wayland) — message always includes the remediation command |
| 4 | window not tileable or geometry rejected (override-redirect, min-size guard, `ApplyFailed` when the backend rejects the rectangle) |
| 5 | stale/inconsistent monitor state |
| 6 | session type not Wayland (`XDG_SESSION_TYPE` is unset, unknown or `x11` — X11 sessions are not supported) — the message names the value and the remediation; never a cross-protocol fallback |
| 7 | `tiler doctor` found a broken subsystem (the red lines on the report name the remediation) |
| 8 | `tiler gui` cannot open: `libgtk-4.so.1` not found (GTK4 is not installed) — the CLI is unaffected |

## Behavior contract

- **Startup path:** read `$XDG_SESSION_TYPE` → register shortcuts (`EnsureAll()`, idempotent, silent — skipped when the GNOME shortcut schemas are absent) → verify helper bus name → get monitors +
  focused window → compute rect → apply → exit. Budget: p95 < 150 ms on an AOT binary
  (keybinding feel). Measure in CI — the probe is `tiler full` with no session bus
  (helper unavailable, so it times the startup path up to the D-Bus attempt, not a tile).
- **Output policy:** success is silent — stdout stays empty (no noise for keybinding
  users); all diagnostics, including the resolved rect that `--verbose` prints, go to
  stderr.
- **Environment dependence:** the *keybinding command string* written by the app differs
  per install channel (system: `tiler left-half`; Flatpak:
  `flatpak run dev.blange.tiler left-half`). The CLI itself is channel-agnostic; only the
  registered command differs (see packaging/flatpak.md). The keybinding manager takes that
  string from its command provider, so a channel change is repaired by re-running
  `tiler doctor --install-keybindings` — the user's own `binding` is left alone.
- **Concurrent invocations:** none needed — each process re-reads state; a race between
  two rapid commands resolves to last-write-wins in the compositor. No locks in v1.

## `tiler doctor`

Prints a human-readable health report: detected session type, backend name + health
detail, helper extension status (Wayland), monitor list with work areas, the effective
config values (GSettings schema installed, `log-level`, helper consent), one row per
position for its shortcut (status, binding, command), install channel. Non-zero
exit if anything is broken. This is the supported troubleshooting entry point.

The report goes to stdout, one line per subsystem with the verdict word (`ok`/`red`)
first, so `tiler doctor > report.txt` captures it; stderr stays empty. Exit 0 when
every row is ok, 7 when any row is red. Rows for subsystems that have not shipped yet
(install channel) print a fixed green "not checked — ships with a later release"
placeholder until their checks exist.

The keybinding rows are informational and sourced from the GNOME custom entry itself:
`keybinding <position>: registered <binding> — <command>` for an entry whose binding
is set, `disabled '' — <command>` for a position switched off in the dialog,
`conflicting <binding> in use by <entry>` when the default belongs to another
shortcut, and `missing` when no entry exists. The rows are green at any count, with
the `--install-keybindings` remediation shown once — under the first row — when no
position is registered; the section is red (exit 7) only when the GNOME shortcut
schemas are missing.

`--install-keybindings` and `--remove-keybindings` are the opt-in keybinding lifecycle
(features/keybindings.md): install prints `created N`, `repaired N` and one `skipped
<position> <binding> — in use by <entry>` line per default another shortcut already owns.
Conflicts are information, not breakage, so either command exits 0; both exit 7 with a
single `tiler:` line on stderr when the GNOME shortcut schemas are missing, since a
session without them cannot register shortcuts at all.
