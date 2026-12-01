# Tiler

Tile the focused window to predefined zones on any GNOME Wayland desktop —
with app-managed keybindings, a small settings dialog, and runtime screen detection.

App id `dev.blange.tiler` · binary `tiler` · D-Bus name `dev.blange.Tiler`

## Current state

Personal tooling: a single .NET 11 Native AOT CLI binary (self-contained, linux-x64)
that moves the focused window via D-Bus to the GNOME "Windows" extension. Started
in 2023 as a fast Rectangle substitute when switching from macOS to Fedora; in
daily use ever since, and now that agentic engineering can carry the work, it
becomes a real application.

- `tiler <position>` — `Full`, `LeftHalf`, `MiddleHalf`, `RightHalf`, `LeftThird`,
  `MiddleThird`, `RightThird`, `LeftTwoThirds`, `RightTwoThirds`, `LeftQuarter`, `RightQuarter`
- Zones are computed for a **hardcoded 3840×1600 screen** (minus a 32px top bar) —
  no runtime monitor detection yet
- No settings UI, no keybinding management, no packaging

Build & test (Linux; only the .NET 11 SDK needed):
`git clone <repo> && cd Tiler` · `dotnet build` · `dotnet test` · ship:
`dotnet publish -c Release -r linux-x64` (Native AOT single binary →
`bin/Release/net11.0/linux-x64/publish/tiler`; AOT publish additionally needs `clang`,
and `zlib1g-dev` on a stock Ubuntu box).

## The plan

v1 turns this into a real, installable application (spike-gated scope, now locked — see
[docs/README.md](docs/README.md)):

- **Wayland window manipulation** — a small dedicated Wayland helper extension
  (auto-install with one-time consent, proven live on GNOME Shell 51 — a fresh install
  only loads after a log out/in)
- **Runtime geometry** — monitor/work-area auto-detection, multi-monitor rules
- **Config & keybindings** — GSettings schema, app-managed `custom-keybindings`
  (zero manual setup)
- **Settings dialog** — small GTK4 UI (opt-in `tiler gui`), proven on x64 and arm64;
  needs the system's GTK4, the CLI works without it
- **Packaging** — Flatpak + OBS first, snap later; GitHub Actions CI/release

The task board (epics, milestones, tasks) lives in the
["Tiler" GitHub project](https://github.com/orgs/langebo/projects) — this repo holds
code and engineering documentation.

## Documentation

| Area | Doc |
|---|---|
| Index | [docs index · decisions · what v1 is](docs/README.md) |
| Architecture | [overview](docs/architecture/overview.md) · [backends](docs/architecture/backends.md) |
| Features | [window positions](docs/features/window-positions.md) · [runtime geometry](docs/features/runtime-geometry.md) · [CLI](docs/features/cli.md) · [keybindings](docs/features/keybindings.md) · [config](docs/features/settings-config.md) · [settings dialog](docs/features/settings-dialog.md) · [Wayland helper](docs/features/wayland-helper.md) |
| Packaging | [Flatpak](docs/packaging/flatpak.md) · [OBS](docs/packaging/obs.md) · [snap](docs/packaging/snap.md) · [CI/release](docs/packaging/ci-release.md) |

## Global constraints

- Native AOT, self-contained single binary; no JIT, no `dotnet` runtime on user machines.
  Targets .NET 11 (STS): support ends May 2027 — the .NET 12 LTS bump is a scheduled
  follow-up chore, not v1 scope.
- Works headless-CLI even without a GUI library present (dialog is an opt-in subcommand).
- No third-party GNOME extension dependency (our own helper is the only Wayland requirement).
- Config and keybinding state live in standard GSettings locations (Flatpak-compatible).
- GNOME support window: current − 2 stable releases (extension path).

## Testing strategy

- **Unit (CI, every PR):** position math, geometry/rounding, keybinding GSettings diffing, config loading — pure functions, no display needed.
- **Integration:** the Wayland helper path needs real GNOME (mutter) — manual smoke
  matrix per supported GNOME release; not automated in CI (no headless mutter).
- **Packaging (CI, on tag):** flatpak-builder bundle builds; OBS source upload verifies with a build on Tumbleweed.