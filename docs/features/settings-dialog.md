# Feature: Settings Dialog (v1) + M0 Spike

## M0 spike (blocking, do before any GUI work)

Goal: prove or kill **GTK4-in-.NET-AOT (net11)** on the two target architectures.

Spike program (throwaway, but kept as `tests/Tiler.AotGui.Spike`):
1. Bind GTK4 via community bindings (`Gir.Core.Gtk4` / GtkSharp4 lineage) with
   `<PublishAot>true</PublishAot>`, linux-x64 **and** linux-arm64.
2. Open a window containing a label, a check button, one event loop round-trip, exit.
3. Record: build success, startup time, binary size, runtime stability under repeated
   open/close (50 cycles).

**Decision gate:**
- Pass (both arches, stable) → dialog proceeds as specced below.
- Fail on one arch → dialog ships for the passing arch only; other arch gets
  `tiler doctor` + config-file-free notice "GUI not available on this architecture".
- Fail entirely → v1 ships CLI-only (GUI descends to post-v1); **everything else in this
  plan is unaffected** — that is the point of isolating the risk here.

If the C# GTK4 bindings are dead/unmaintained at spike time, the allowed alternatives
(in order): (a) hand-rolled P/Invoke against `libgtk-4.so` for the ~12 widgets we need
(deliberately finite), (b) drop GUI per gate. No other frameworks.

## Dialog scope (small on purpose)

One window, ~400×520, four sections. Launched via `tiler gui` (also from a `.desktop`
file: "Tiler Settings").

1. **Status** — session type, backend active?, helper installed/enabled/running
   (Wayland), install channel. One-line verdict per row, red/amber/green dot.
2. **Shortcuts** — one row per position: enable toggle + accelerator editor
   (GNOME `GtkAccelEditor`-style: user presses the combo, we write the GSettings
   accelerator string). The box reads keys only after a click on it — or Space/Return on
   the focused button — and one accepted combination ends that capture; an unarmed row
   shows its stored binding and consumes nothing. Buttons: *Reset to defaults*, *Remove
   all Tiler shortcuts*.
3. **Helper (Wayland only)** — status, *Install/Reinstall helper*, *Restart shell
   prompt* (explanatory), *Uninstall helper*.
4. **About** — version, links (repo, blange.dev), `doctor` output copy button.

Behavior:
- Edits apply immediately (GSettings write + KeybindingManager sync); no Apply button.
- While the dialog is open it listens for keybinding/monitor changes made elsewhere and
  refreshes (no write conflicts expected; last-writer-wins is fine).
- The dialog is the **only** process allowed to write GSettings; CLI is read-only
  (except `install-helper`).
- Startup: AOT, no JIT; target < 500 ms to first frame (measured, non-blocking metric).

## AOT notes

- GTK4 pulls a lot of native symbols; expect the AOT binary to grow ~30–60 MB. Accepted
  (compare: Rectangle-class apps ship similarly). Track size in CI.
- All C#→GTK calls go through one `Gui/` module so the bindings surface stays auditable;
  no reflection in that module (AOT analyzer must stay clean).

## Visual identity (TL-507)

The dialog has to read as a designed GNOME app rather than a scaffold. Everything below is
appearance; none of it changes behaviour.

- **Chrome.** A `GtkHeaderBar` is the titlebar: the window title plus a menu button holding
  *About Tiler* (a `Gtk.AboutDialog` with the app icon `dev.blange.tiler`, the version and
  blange.dev — the same data the About section shows) and *Quit*. The About **section** stays in
  the window: its copy-doctor-output button is content, not chrome.
- **Hierarchy.** Each section is a `GtkFrame` — the theme's own card border, since `.card` is
  libadwaita's and this dialog takes no libadwaita dependency — holding a `.title-4` heading label
  above the content, with the single spacing scale in `Gui/Layout.cs`. Adwaita's built-in style
  classes only, no custom CSS file, and the Shortcuts footer actions sit right-aligned at the
  bottom of their column. The nominal window size stays `400×520`; its width is whatever the rows'
  natural width is (measured 477 px before this pass, 505 px with the pictogram column).
- **Pictograms.** `Gui/TileIcons.cs` draws every mark in cairo in the app icon's flat tile-grid
  family: one per Status row's subsystem, the Helper row, and every Shortcuts row (the monitor
  field with the region that binding tiles into accented), plus the severity verdicts as
  rounded-square marks. Two tones of the widget's own foreground, so light and dark follow the
  system theme; the app icon's `#3584e4` accent is the only fixed colour, and the verdicts keep the
  GNOME green/amber/red the dot always had.
- **No icon assets.** Nothing is added to an icon theme and no SVG is loaded at runtime: a shipped
  SVG needs librsvg at runtime, and no theme symbol is in this family.

### Screenshots

```bash
scripts/gui-screenshots.sh ./out/tiler after        # → screenshots/after-{light,dark}.png
```

Needs a real Wayland GNOME session (`XDG_SESSION_TYPE=wayland`, `WAYLAND_DISPLAY` set) with GTK4,
and nothing else. The capture is the dialog's own test-only `tiler gui --screenshot <path>` flag
(deliberately absent from [cli.md](cli.md), like `--cycles`): it renders the presented window
through GTK and writes the PNG 3 s after the first frame, once the status gather has landed, then
quits. A D-Bus capture is not available — GNOME Shell 51 answers `org.gnome.Shell.Screenshot`
with "ScreenshotWindow is not allowed" for ordinary clients, and the portal has no window-only
mode. The script forces `GTK_THEME=Adwaita:light|dark` for the two variants, fails loudly (non-zero)
on a missing, unparsable or implausibly sized PNG, and reads the size tolerance as 300–2000 px per
side so a scale-2 session works. `screenshots/` is gitignored: the PNGs are PR attachments, not
commits.

## Testing

GUI: no automated UI tests in v1 (Cypress-level tooling for GTK4 is not a dependency
we take on). Manual matrix per M4: Wayland × x64 + arm64 × fresh profile.
The accelerator→GSettings-write path **is** unit-tested (it's just the KeybindingManager), and so
is the one GTK-free piece of the pictograms — the position→region table, by `TileIconsTests`.

## Manual matrix (M4 sign-off — TL-506, 2026-12-07)

Workstation: openSUSE Tumbleweed, GNOME Shell 51.1, GTK 4.24.2, Wayland session. "Executed"
means the real dialog was driven on that session; a cell that cannot exist says so.

| Session × architecture | Result | Evidence |
|---|---|---|
| Wayland × x64 | **Pass** for the dialog (sign-off below); RSS criterion **accepted limitation** (~1.3 MiB per open/close cycle, see below) | Run 1 machine evidence: `bash scripts/gui-matrix-rss.sh ./out/tiler` on the AOT binary — 50 cycles, exit 0, `first-frame-ms 81.0`, 0 gircore warnings, isolation proof passed and `~/.config/dconf/user` sha256 `3679401…a6d6e7` identical before and after. Real-session click-through: **signed off** 2026-12-08 on build `0ed00d2` (Run 2c, see below) |
| Wayland × arm64 | accepted limitation — no arm64 desktop here | CI job `gui (linux-arm64)` in `.github/workflows/ci.yml` runs the same `--cycles 50` smoke on native arm64 hardware; the GUI is **not** cut for arm64 (M0 spike, both arches) |
| X11 × x64 | N/A by design | An X11 session is rejected with exit 6, never tiled through `$DISPLAY` ([cli.md](cli.md) ## Exit codes) |
| X11 × arm64 | N/A by design | same |

**Run 1 (measured 2026-12-07).** Isolation: the canary written under the named profile is
visible there and absent from the caller's environment, and the real db hash is unchanged by it
and after the run; the temporary db is deleted. Stability: 50/50 windows, exit 0, 0 gircore
"obsolete dotnet instance" warnings. Memory: **the plan's rule fails** — 25 VmRSS samples,
quintile medians 79,900 / 113,088 / 128,784 / 144,084 / 157,756 KiB, i.e. +78 MiB against the
2 MiB allowance above the first quintile, so this cell did not pass and the finding is open.
What the numbers say: the peak grows ~1.3 MiB per open/close cycle with no plateau (peaks at
1 / 5 / 10 / 25 / 50 / 100 / 150 cycles: 91.8 / 109.4 / 114.7 / 134.8 / 161.8 / 223.3 / 273.5
MiB), and three controls narrow where it is not. A bare GTK4 window on the same box with the
same probe grows ~0.11 MiB/cycle (M0 spike, 1 / 50 / 150 → 118.1 / 126.0 / 135.1 MiB), so GTK
itself is not it. The managed heap stays at 5–11 MB across the same cycles, so the retained
memory is native. glibc trimming changes nothing (`MALLOC_TRIM_THRESHOLD_=0 MALLOC_TOP_PAD_=0
MALLOC_ARENA_MAX=1` at 50 cycles → 156.3 MiB), so allocator retention is out. A build without
this branch's three fixes measured the same curve, so TL-506 did not introduce it. What is left
is this dialog's own per-window work — the sections it builds on top of the same GTK window —
and a timeboxed retention hunt did not name the retainer.

**Accepted limitation (maintainer decision, 2026-12-07).** The stability half of this cell is
green (50/50 windows, exit 0, zero wrapper warnings); the memory rule is not, and the retention
is accepted rather than fixed in v1: it is bounded by the dialog's process lifetime, a user opens
and closes the settings window a handful of times per session (~1.3 MiB each, so tens of MiB in
any realistic use), and the mechanism is not in the dialog's own bookkeeping — managed heaps are
flat, the allocator and GTK are ruled out above, and the leading remaining hypothesis is that
GirCore 0.8.1's toggle-ref keeps managed wrappers of widgets with signal handlers alive, so a
closed window is never finalised natively. Acting on that hypothesis means a bindings upgrade
(an AOT- and trim-sensitive dependency change) and a re-measured curve, which belongs in its own
task, not in a sign-off task. Risk if that estimate is wrong: a scripted or long-running use of
`tiler gui` (hundreds of open/close cycles without exiting) grows without plateau.

**Re-run after the review fixes (same build rules).** `bash scripts/gui-matrix-rss.sh ./out/tiler`
again on the fixed AOT binary: isolation proof passed, real db sha256 identical, 50/50 windows,
exit 0, `first-frame-ms 76.6`, verdict **fail** — quintile medians 63,904 / 114,168 / 130,372 /
144,296 / 157,356 KiB. The rule is not tuned and the finding is unchanged by the fixes.

**Provenance — two rounds.** The first click-through (v1 build) found three defects, all fixed
in this branch on 2026-12-07:

- **A — wrappers finalised while native code held them.** gircore logged 289 "obsolete dotnet
  instance still used by native code" warnings in one GC batch. The dying population is the
  5-second Status gather's fresh `GirCoreKeybindingStore` (`Doctor.cs:81`) plus the transient
  `Gio.Settings` per built-in schema in `Accelerators()`; the dialog's own store did not go dead
  (it is rooted through the `OpenWindow` closure), and which single dead wrapper fed the
  truncated read is not settled. Fixed: one store per process (`GirCoreKeybindingStore.Open()`
  returns a `Lazy` shared instance, so doctor, the dialog and `tiler keybinding` read the same
  native objects), `using` on the transient, and a lock around the entry cache the gather thread
  shares. Tests: `KeybindingStore_Open_ReturnsTheProcessWideStore`,
  `KeybindingStore_WrappersSurviveForcedGC`.
- **B — a shortcut edit persisted a truncated `custom-keybindings` list.** Every entry block
  survived while the list read came back cut to one path, and the edit appended onto it. Fixed
  fail-closed: `KeybindingManager.CurrentPaths()` rejects a read that misses a Tiler path whose
  `command` still lives (`KeybindingListUnreadable`, nothing written, the dialog's frame shows
  "could not read your shortcuts; nothing was changed"), the append is a union of what was read
  and the new path, and the post-write compare stays as a no-retry tripwire
  (`KeybindingListInconsistent` → "shortcuts may be inconsistent — run `tiler doctor`"). Tests:
  `SetBinding_StaleListRead_WritesNothingAndRaises`,
  `SetBinding_AppendKeepsEveryExistingPath`,
  `SetBinding_PostWriteMismatch_RaisesWithoutASecondWrite`, and
  `EnsureAll_UnlistedPathWithEmptyCommand_IsRecreatedNotRejected` and
  `EnsureAll_UnlistedPathWithLiveCommand_RelistsItInsteadOfRejecting` pinning that the guard
  leaves `doctor`'s self-healing intact — the guard refuses only the dialog's edit, or a user in
  the truncated state could never repair it.
- **C — the harness's isolation did not hold.** Its `XDG_CONFIG_HOME` redirect did not provably
  keep the product off the caller's dconf db. Replaced by a named dconf database
  (`DCONF_PROFILE=user-db:…`, the private-bus plan's substitute: this host has neither
  `dbus-daemon` nor `dbus-run-session`, and `dbus-broker` refuses to run standalone) with a
  canary write/read proof, a sha256 of the real db before and after, and fail-closed abort
  (`ISOLATION PROOF FAILED`) before any product interaction. Tests: `GuiMatrixScriptTests`
  (leaking stub aborts, compliant stub proceeds).

**D — the capture box dropped Super (found by Run 2, the real session; the machine run could not
see it).** Run 2's human click-through reported the captured combo "registered without the super
button", and for a Super-only attempt "label unchanged, no hint". Measured cause: GTK4 gives Super
its own virtual mask, `GDK_SUPER_MASK = 1 << 26` — the bit a Wayland press actually carries —
while `GDK_MOD4_MASK = 1 << 6` (`0x40`) is only the X11 modifier-name spelling.
`src/Tiler/Gui/AcceleratorFormat.cs` had `private const uint MOD4 = 0x40;` as its sole Super bit,
so `Super+Ctrl+B` formatted as `<Ctrl>B` and a Super-only press matched neither Ctrl nor Alt nor
"Super" and returned null. That is also the mechanism behind the first run's `tiler-full`
binding coming back as `'<Ctrl>B'`: the user held Super, the string never contained it. It does
**not** explain defect B — the truncated list stays as recorded, unsettled as to which wrapper
read stale; D explains only the missing `<Super>` part. Nothing was written in the failed attempt
(the 11 Tiler entries and every binding in `~/.config/dconf/user` are byte-identical to the
pre-run backup), so this was capture-side only. Fixed: both masks are declared and accepted as
Super (`SUPER_MASK`, `<Super>` printed once, never twice), and the "needs Ctrl, Alt or Super" rule
counts the Super bit on its own, so `Super+h` is now `<Super>H` while Shift alone is still
rejected; the file stays GTK-free and unit-tested without a display. Tests:
`SuperInEitherGdkSpelling_CountsAsAModifierAndPrintsOnce` (GDK4 bit, Super-only, Super+Alt, and
the `0x40` compatibility alias) and `SuperWithAKeyThatCannotBeNamed_IsRejected` (the hint path),
both red before the fix; the existing canonical-order and default-table theories now run on the
GDK4 bit and pin `<Super><Ctrl>…` / `<Super><Alt>…` / then `<Shift>` ordering. The spelling in
[keybindings.md](keybindings.md) ## Default bindings is unchanged — the fix makes the editor
produce what the spec already listed.

A fourth lifetime defect was found while fixing A: GTK4 emits `destroy` for toplevels only, so
the sections' own `OnDestroy` handlers never ran and every closed window leaked its config
subscriptions. `ShortcutsSection.Detach()` / `HelperSection.Detach()` are now called from the
window's `destroy`.

**E — the capture box was always listening (found by Run 2b, the same real session, after D's
fix).** The user reported: a combination registers, and "I would then expect that to be done.
Currently capture-mode stays active and I can register a different combination immediately …
otherwise I ran into the situation of accidentally registering something even though I wanted to
do something completely different." Cause: `ShortcutsSection` put an `EventControllerKey` on
capture button in the capture phase and handled every key press for the row's whole lifetime, so
nothing distinguished "the user asked to capture" from "a key arrived while that button had
focus" — every later keystroke silently rewrote the binding. Fixed: a row is armed by a click (or
Space/Return, which the unarmed controller now lets through to the button's own activation) and
one valid combination — or Escape — ends the capture; while armed the row's existing hint label
says it is waiting, an unusable press keeps it armed with the old hint text, and arming a row
disarms any other, so exactly one box listens at a time. The write-through path (`Report`,
`Capture`, `Clear`, `Toggle`), the union/guard behaviour and `Detach()` are unchanged. The
"armed or not → what this press means" table is a GTK-free function (`Gui/CaptureArming.cs`),
unit-tested by `CaptureArmingTests` (pass-through when unarmed, swallow a modifier, Escape
clears, reject keeps it armed, a valid combination captures and so ends the capture); the widget
wiring itself has **no headless test** — GTK-bound, and the repo takes no UI-automation
dependency (§ Testing). Manual check that covers it, on the next Run 2: click one row's box, press
`Super+Ctrl+B` (label shows `<Super><Ctrl>B`, the waiting hint clears, and a following unrelated
keystroke changes nothing), click the box again and press Escape (row clears), and click a second
row while the first is armed (only the second one captures).

**Sign-off: Boris, 2026-12-08** — real-session click-through (Run 2c) on the AOT build `0ed00d2`
carrying D's and E's fixes, workstation openSUSE Tumbleweed / GNOME Shell 51.1 / GTK 4.24.2 /
Wayland, `first-frame-ms 45.4`, zero gircore warnings, and the two shortcut subtrees byte-identical
to the pre-run backup afterwards. Every checklist line behaved as specified: the capture box arms
on click and ends after one combination (a following unrelated keystroke changes nothing, the
situation that cost the user a binding earlier), `<Super>` survives capture, Escape clears,
toggles and labels survive close/reopen, Helper and About render live, and the captured combo
tiles the focused window. Two findings from this run are recorded rather than fixed here:

- **Firefox ignores quarter and middle-half placements** while Ghostty and GNOME Text Editor tile
  correctly with the same bindings on the same session. The computed rectangles are verified
  correct (`--dry-run`: `LeftQuarter -> x=0 y=32 480x1168`, `RightQuarter -> x=1440 …`) and
  `tiler doctor` is green (wayland, helper 1.0.0, `1920x1200`, work area `1920x1168 at 0,32`,
  scaling 1.0), so this is a window-constraint interaction in that application, not a Tiler
  geometry bug — out of this task's scope, worth its own look if it recurs.
- **One GDK warning at close** (`gdk_frame_timings_presented() called on discarded frame`) —
  cosmetic, no crash, no wrapper warnings; noted so a future run does not treat it as new.

The first Run 2 found D, the second found E, both as above; this sign-off is on the build that
carries both fixes. Run 1 above is machine evidence only.

## M0 spike result — **Pass**

Spike: `tests/Tiler.AotGui.Spike` (throwaway, outside `Tiler.sln`, so no shipped code or test
depends on GTK), bindings `GirCore.Gtk-4.0` 0.8.1. Window = label + check button, one
main-loop round-trip, exit 0; `--cycles 50` repeats open/close. Both architectures published
with `PublishAot=true`, net11.0.

| Measurement | linux-x64 | linux-arm64 |
|---|---|---|
| AOT publish | ok, 0 trim/AOT-analyzer warnings | ok, 0 trim/AOT-analyzer warnings |
| First frame after process start (median of 5, native) | **125 ms** (cold 1232; then 127, 125, 124, 120) | **144 ms** (cold 1502; then 144, 142, 141, 146) |
| First frame, same run on a dev workstation | 261 ms median (255–347) | not applicable |
| Process start → exit, one window (dev workstation) | 388 ms median (359–401) | not measured |
| 50× open/close | **50/50 windows, exit 0** | **50/50 windows, exit 0** |
| Spike binary (CI publish) | 2,910,152 B | 3,077,888 B |
| Shipping `tiler`, same publish config | 5,923,976 B | 6,161,328 B |

Provenance — every number above is measured, none estimated:
- **Native, both arches, CI**: `gui-spike (linux-x64)` on `ubuntu-24.04` and
  `gui-spike (linux-arm64)` on `ubuntu-24.04-arm`, i.e. real arm64 hardware. The first-frame
  stopwatch starts at managed entry, so loader time (~tens of ms) is excluded — the metric is
  slightly optimistic, and still an order of magnitude inside the target.
- Dev-workstation x64 cross-check: openSUSE Tumbleweed, GTK 4.24.2, Mesa, same AOT binary.
- An earlier arm64 run under qemu-user (2,485 ms) was ~10× inflated by emulation and is
  superseded by the native runner number above.

Bindings: `Gir.Core` is alive — `GirCore.Gtk-4.0` 0.8.1 released 2026-07-12,
0.9.0-preview.2 on 2026-11-26, commits on 2026-11-26, repo not archived
(github.com/gircore/gir.core). The package id in the task was wrong: it is `GirCore.Gtk-4.0`,
not `Gir.Core.Gtk4`. No AOT workaround was needed (0 analyzer warnings), so alternative (a)
hand-rolled P/Invoke was not used. 0.8.1 carries net10 assets that net11 consumes fine;
0.9.0-preview.2 adds a net11 asset. Pin 0.8.1.

**What the binary-size number really means.** Native AOT compiles only our managed code;
Gir.Core P/Invokes `libgtk-4.so.1`, so GTK stays a shared system library (13 MB plus ~118
transitive libraries on openSUSE) and does not inflate our binary. The spike binary is
therefore *smaller* than `tiler` (2.9 MB vs 5.9 MB), not the +30–60 MB predicted above.
Consequence: the settings window needs GTK4 present on the machine. Without it, touching a
`Gtk` type aborts the process — `DllNotFoundException: Unable to load shared library
'libgtk-4.so.1'`, exit 134 (measured) — so `tiler gui` must probe for `libgtk-4.so.1`
*before* loading the GUI module and print the "GUI not available on this system" notice
instead of crashing. That probe is M1 work.

### Fallback consequences (gate table, resolved)

- **Pass (this decision)** → the dialog ships for both architectures, exactly as specced below.
- Fail on one arch → dialog ships for the passing arch only; the failing arch gets
  `tiler doctor` plus the config-file-free notice "GUI not available on this architecture".
  Not needed: both arches passed natively.
- Fail entirely → v1 ships CLI-only, GUI descends to post-v1; everything else in this plan is
  unaffected. Not needed.

**Non-engineer summary — we will ship a settings window in v1**, because a small GTK4 window
works inside our own self-contained, ahead-of-time-compiled program on both processor
architectures we ship, opens and closes fifty times in a row without a failure, and appears on
screen about a seventh of a second after launch — well inside our half-second target. The one
new requirement is that the window needs the machine's GTK4 desktop library, which GNOME
desktops provide (minimal/server installs may lack it); the command line keeps working without
it, and `tiler gui` will say so plainly instead of failing.
