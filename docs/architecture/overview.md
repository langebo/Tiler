# Architecture Overview

## Layers

```
┌──────────────────────────────────────────────────────────────────┐
│ Entry points (one AOT binary, `tiler`)                          │
│   tiler <position>        CLI (keybindings call this)           │
│   tiler gui               settings dialog (GTK4)                │
│   tiler install-helper    Wayland extension install (consent UI) │
│   tiler doctor            diagnostics (backend, helper, config)  │
├──────────────────────────────────────────────────────────────────┤
│ Engine (pure C#, display-agnostic)                              │
│   Position math · Monitor model · Tile computation · Routing    │
├──────────────────────────────────────────────────────────────────┤
│ Backends (IWindowBackend)                                       │
│   WaylandBackend      D-Bus proxy → own GNOME extension helper   │
├──────────────────────────────────────────────────────────────────┤
│ Cross-cutting                                                   │
│   Config (GSettings dev.blange.tiler) · KeybindingManager       │
│   (GSettings media-keys)     · Environment detection            │
│   (XDG_SESSION_TYPE) · Logging (stderr, --verbose)              │
└──────────────────────────────────────────────────────────────────┘
```

## Process model

- **No daemon in v1.** Every CLI invocation is a short-lived process: detect environment →
  select backend → resolve focused window + monitor → compute tile → apply → exit.
  This keeps startup cost low (AOT) and is what a keybinding-spawned process should be.
- The settings dialog (`tiler gui`) is the only long-lived process; it can additionally
  persist while the user edits shortcuts.
- `install-helper` writes extension files and GSettings, then exits. Verification
  (probe of the helper's D-Bus name) happens on next CLI run, not in the installer.

## Environment selection

1. `XDG_SESSION_TYPE` is the primary switch: `wayland` → WaylandBackend; anything else
   (including `x11`) is a clear error with its own exit code (6, see cli.md) — **no
   silent cross-protocol fallback**. X11 sessions are not supported. Exit code 3 stays
   for "no backend available" (helper extension inactive on Wayland).

## Solution layout (proposed)

```
Tiler.sln
├── src/
│   ├── Tiler/                  CLI entry, engine, keybinding mgr (the binary)
│   │   ├── Engine/             Models.cs (Monitor, FocusResult, TileRect, HealthStatus),
│   │   │                        TilerErrors.cs; Position, TileCalculator, Routing (TL-202+)
│   │   ├── Backends/
│   │   │   ├── IWindowBackend.cs   the backend contract
│   │   │   ├── BackendFactory.cs   session detection; the only place a protocol is chosen
│   │   │   └── Wayland/        D-Bus proxy (Tmds source gen), helper checks
│   │   ├── Config/             GSettings access
│   │   ├── Keybindings/
│   │   ├── Gui/                GTK4 dialog (conditional; see settings-dialog.md)
│   │   └── Dbus/               current SNI/D-Bus proxy sources (move to Backends/Wayland/ in E1)
│   └── Tiler.Helper/           (packaging-only) the GNOME extension (C/JS, not C#)
├── tests/
│   ├── Tiler.Tests/            xunit: math, config diffing, keybindings
└── packaging/                  flatpak/, obs/, snap/
```

The extension itself is JavaScript (GNOME Shell ESM) + metadata; it is **not** a C#
project — it ships in `src/Tiler.Helper/` for versioning convenience only.

## Key invariants

- All tile math is pure: `(Monitor, Position) → Rectangle`, unit-testable, no backend calls.
- Backends never compute geometry; they only (a) report monitors + focused window and
  (b) apply a rectangle.
- The helper extension is the *only* component that touches mutter internals; it exposes
  a small stable D-Bus API (see features/wayland-helper.md) so the C# side never changes
  when mutter churns underneath.