# GNOME compatibility matrix

The insurance policy behind "runs on every GNOME desktop": what was verified, on which GNOME,
when, and what did not hold. `docs/features/wayland-helper.md` sets the supported window
(**current − 2**); this file is the record that the window actually works.

Nothing here is a spec — `docs/` is. This is evidence plus the process that keeps it fresh.

## Supported window

Current stable is **GNOME 51**, so the window is 51 / 50 / 49 — the `shell-version` list in
`src/Tiler.Helper/metadata.json`. When a new stable ships, the oldest row leaves the table and the
new release enters it (the reminder workflow below opens the issue).

## Matrix

One row per cell = one release × one architecture. The row is written by
`packaging/gnome-matrix.sh`; the workaround column and the evidence link are filled in by hand
after reading the run's JSON.

| GNOME | Arch | Result | Date | Workaround | Evidence |
|---|---|---|---|---|---|
| GNOME 51 | x64 | passed | 2026-12-02 | — | `packaging/matrix-results/2026-12-02-51-x64.json` |
| GNOME 51 | arm64 | no hardware | | | |
| GNOME 50 | x64 | not run | | | |
| GNOME 50 | arm64 | no hardware | | | |
| GNOME 49 | x64 | not run | | | |
| GNOME 49 | arm64 | no hardware | | | |

`no hardware` is the issue's "arm64 if hardware exists": the project has no arm64 GNOME machine
today, and a cell that was never run is marked, never left blank.

A cell is green only when the whole sequence below passed. Anything else carries its workaround
("widen `GEOM_TOLERANCE_PX` to 2: 1px frame border on Adwaita", "`WINDOW_CMD=gnome-terminal`:
no `gnome-text-editor` in that image") so the next reader knows what was actually different.

## The sequence

`packaging/gnome-matrix.sh` runs this unattended and verifies **applied geometry**, not exit
codes: after each tile it asks the helper for the focused window's rectangle and compares it to
the grid cell `TileCalculator` computes (±1px, the same tolerance as rule 3).

1. session check — a matrix cell is a GNOME Wayland session; anything else is the wrong run.
2. `tiler install-helper --yes` — skipped when the helper is already active.
3. `tiler doctor` — must exit 0; a red row means the cell is not a matrix cell yet.
4. test window up, focused.
5. all 11 positions from `src/Tiler/MoveOptions.cs`, geometry checked against the grid.
6. `full` lands on the work area, not the monitor — the bar exclusion the helper exists for.
7. extension lifecycle: `gnome-extensions disable` → `tiler full` exits 3 with the install
   remediation → `tiler doctor` exits 7 with the enable remediation → enable → doctor green.
8. `tiler install-helper --remove` — leaves the machine as it was.

Exit 0 = every step green. Exit 1 = a step failed; its JSON says which. Exit 3 = the helper was
just installed and the shell only scans it at start: **log out, back in, run the same command
again** (`docs/features/wayland-helper.md` step 5). That is the only manual interruption.

## Running a cell

On the machine under test, with the `tiler` binary for that install channel:

```bash
TILER_BIN=/path/to/tiler bash packaging/gnome-matrix.sh
```

It prints the result file path and the finished matrix row; paste the row into the table above,
then check the JSON into `packaging/matrix-results/` next to it (the file name is
`<date>-<gnome>-<arch>.json`, so one file per cell per day and nothing is overwritten across
cells).

| Variable | Default | When to change it |
|---|---|---|
| `TILER_BIN` | `tiler` | run a published/OBS/Flatpak binary instead of the one on `PATH` |
| `GDBUS_BIN` | `gdbus` | non-standard introspection tool path |
| `WINDOW_CMD` | `gnome-text-editor` | that editor is not in the image — any app that opens a focused, resizable window |
| `GEOM_TOLERANCE_PX` | `1` | a themed frame border shifts the applied rect; say why in the workaround column |

Results are never ignored by git: a JSON in `packaging/matrix-results/` is evidence a table row
cites, so it gets committed. A throwaway run on a machine that is not producing a row should be
deleted rather than committed.

## After a GNOME release

`docs/packaging/ci-release.md` § Versioning & cadence: when a new GNOME stable ships, **cut a
patch release within two weeks** carrying the mutter-surface compatibility fix, with the matrix
green. The matrix run is what says the fix is needed at all — a red cell on the new release is
the bug report.

Ownership, so this does not rely on memory:

- `.github/workflows/matrix-reminder.yml` — monthly cron against the announced GNOME release
  dates; opens the run issue once a release is due and this table has no row for it. Runs on
  `main` only (`workflow_dispatch` smoke-tests the path on a branch).
- `.github/ISSUE_TEMPLATE/gnome-matrix.md` — the checklist that issue carries.
