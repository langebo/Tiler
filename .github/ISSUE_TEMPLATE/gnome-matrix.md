---
name: GNOME matrix run
about: Compatibility matrix run for a new GNOME release (TL-304)
title: 'GNOME <release> matrix run due'
labels: ''
assignees: ''
---

The supported window moved: cut a patch release within **two weeks** carrying the
mutter-surface fix, with every cell below green or documented
(`docs/packaging/ci-release.md` § Versioning & cadence).

Process and table: `packaging/gnome-matrix.md`. Runner: `packaging/gnome-matrix.sh`.

## Cells

Run `TILER_BIN=/path/to/tiler bash packaging/gnome-matrix.sh` once per cell, on a real GNOME
Wayland session of that release. A first run on a machine without the helper stops and asks for
a log out / back in; run the same command again afterwards.

- [ ] newest release, x64
- [ ] newest release, arm64 (skip and record "no hardware" when there is no arm64 machine)
- [ ] newest release − 1, x64
- [ ] newest release − 2, x64
- [ ] each older cell re-run on its original release (regression check)

## Record

- [ ] every cell pasted into the table in `packaging/gnome-matrix.md`, with its workaround
      column filled in where the cell needed one
- [ ] every `packaging/matrix-results/<date>-<release>-<arch>.json` committed next to the table
- [ ] `shell-version` in `src/Tiler.Helper/metadata.json` covers the new window
- [ ] red cells filed as their own bug, with the failing step name from the JSON
- [ ] patch release cut within two weeks of the GNOME release (`docs/packaging/ci-release.md`)
- [ ] this issue closed only when every cell is green or carries a documented workaround
