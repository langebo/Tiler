#!/usr/bin/env bash
# TL-304: one GNOME compatibility matrix cell, end to end (packaging/gnome-matrix.md).
# Dev-only: nothing in src/ or the shipped binary references this file.
#
# The sequence is the issue's fixed one — install-helper, doctor, all 11 positions on one
# monitor, `full` bar exclusion, disable/re-enable — and every step is verified against the
# *applied geometry* read back from the helper, not against exit codes alone: a backend that
# answers 0 and moves nothing is exactly the regression this is here to catch.
#
# A freshly installed extension is only scanned at shell start (wayland-helper.md step 5), so a
# first run on a machine without the helper stops after the install and says so. The same command
# after logging back in completes everything unattended.

set -uo pipefail

TILER_BIN=${TILER_BIN:-tiler}
GDBUS_BIN=${GDBUS_BIN:-gdbus}
WINDOW_CMD=${WINDOW_CMD:-gnome-text-editor}
# Client vs frame coordinates: a themed frame border can shift the applied rect past 1px, the
# tolerance TileCalculator.IsAtRect uses. Widen this only with the reason recorded in the table.
GEOM_TOLERANCE_PX=${GEOM_TOLERANCE_PX:-1}

BUS_NAME=dev.blange.Tiler
OBJECT_PATH=/dev/blange/Tiler
EXTENSION_ID=tiler@blange.dev
POSITIONS=(full left-half middle-half right-half left-third middle-third right-third
	left-two-thirds right-two-thirds left-quarter right-quarter)

results_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/matrix-results
steps=()
failed_step=""

# --- result recording -------------------------------------------------------

# Enough for a single-line JSON string: the values are versions, paths, rects and tiler's own
# one-line messages, none of which survive a quote or a newline as a literal.
json_escape() { printf '%s' "$1" | tr -d '\\"\n\r\t'; }

record() {
	steps+=("$(printf '{"name":"%s","status":"%s","detail":"%s"}' "$1" "$2" "$(json_escape "$3")")")
	[ "$2" = failed ] && failed_step=$1
	return 0
}

# Long lines in a report are clipped: the JSON is evidence, not a log dump.
detail() {
	local text=$1
	[ "${#text}" -le 300 ] && printf '%s' "$text" || printf '%s…' "${text:0:300}"
}

write_result() {
	mkdir -p -- "$results_dir"
	local file=$results_dir/$today-$gnome_release-$arch.json
	{
		printf '{\n'
		printf '  "date": "%s",\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
		printf '  "host": "%s",\n' "$(json_escape "$(uname -n)")"
		printf '  "gnomeVersion": "%s",\n' "$(json_escape "$gnome_version")"
		printf '  "gnomeRelease": "%s",\n' "$(json_escape "$gnome_release")"
		printf '  "arch": "%s",\n' "$(json_escape "$arch")"
		printf '  "tilerVersion": "%s",\n' "$(json_escape "$tiler_version")"
		printf '  "tolerancePx": %s,\n' "$GEOM_TOLERANCE_PX"
		printf '  "passed": %s,\n' "$([ -z "$failed_step" ] && printf true || printf false)"
		printf '  "failedStep": %s,\n' "$([ -z "$failed_step" ] && printf null || printf '"%s"' "$(json_escape "$failed_step")")"
		printf '  "steps": [\n'
		local first=1 entry
		for entry in "${steps[@]}"; do
			[ "$first" = 1 ] || printf ',\n'
			first=0
			printf '    %s' "$entry"
		done
		printf '\n  ]\n}\n'
	} >"$file"
	printf '%s' "$file"
}

# The table row for packaging/gnome-matrix.md, columns in the order that file documents.
finish() {
	local file verdict
	file=$(write_result)
	verdict=$([ -z "$failed_step" ] && printf passed || printf 'FAILED at %s' "$failed_step")
	printf '\nresult: %s\n' "$file"
	printf '| GNOME %s | %s | %s | %s | — | `%s` |\n' \
		"$gnome_release" "$arch" "$verdict" "$today" "${file#"$repo_dir"/}"
}

fail() {
	record "$1" failed "$2"
	printf 'gnome-matrix: %s failed: %s\n' "$1" "$2" >&2
	finish
	exit 1
}

# --- helper D-Bus reads -----------------------------------------------------

run_tiler() {
	tiler_out=$("$TILER_BIN" "$@" 2>&1)
	tiler_status=$?
}

# `gdbus call` prints one string out-argument as a GVariant tuple: ('<json>',). The helper's
# payload is flat JSON (wayland-helper.md ## Identity & interface), so dropping the wrapper and
# splitting on object braces is all the parsing this needs — no jq on the target machines.
helper_json() {
	"$GDBUS_BIN" call --session --dest "$BUS_NAME" --object-path "$OBJECT_PATH" \
		--method "dev.blange.Tiler.$1" 2>/dev/null | sed -e "s/^('//" -e "s/',)\$//"
}

helper_running() { helper_json Version >/dev/null 2>&1; }
helper_gone() { ! helper_running; }
doctor_clean() { "$TILER_BIN" doctor >/dev/null 2>&1; }

# One field out of a flat JSON object on one line. The title is stripped first so a window title
# cannot supply the match; the greedy prefix keeps the last occurrence, which is the only one left.
num() {
	sed -n "s/.*\"$2\":\(-\{0,1\}[0-9]\{1,\}\).*/\1/p" <<<"$1"
}

focused_fields() {
	helper_json List | sed -e 's/"title":"[^"]*",//g' | tr '{' '\n' | grep '"focused":true' | head -n 1
}

monitor_fields() {
	helper_json GetMonitors | tr '{' '\n' | grep -m 1 '"name"'
}

# The focused window's client rect; fails when nothing focused reports geometry.
window_rect() {
	local fields x
	fields=$(focused_fields)
	x=$(num "$fields" x)
	[ -n "$x" ] || return 1
	printf '%s %s %s %s' "$x" "$(num "$fields" y)" "$(num "$fields" width)" "$(num "$fields" height)"
}

# The grid from src/Tiler/Engine/TileCalculator.cs with one row: cols, column start, column span.
# This table is the second implementation on purpose — if the calculator changes, the matrix and
# the golden numbers in gnome-matrix.md have to change with it, and that is the point.
grid() {
	case "$1" in
	full) printf '1 0 1' ;;
	left-half) printf '2 0 1' ;;
	middle-half) printf '4 1 2' ;;
	right-half) printf '2 1 1' ;;
	left-third) printf '3 0 1' ;;
	middle-third) printf '3 1 1' ;;
	right-third) printf '3 2 1' ;;
	left-two-thirds) printf '3 0 2' ;;
	right-two-thirds) printf '3 1 2' ;;
	left-quarter) printf '4 0 1' ;;
	right-quarter) printf '4 3 1' ;;
	esac
}

expected_rect() {
	local cols start span cell x width
	read -r cols start span <<<"$(grid "$1")"
	[ -n "${cols:-}" ] || return 1
	cell=$((work_w / cols))
	x=$((work_x + start * cell))
	if [ $((start + span)) -eq "$cols" ]; then
		width=$((work_x + work_w - x))
	else
		width=$((span * cell))
	fi
	printf '%s %s %s %s' "$x" "$work_y" "$width" "$work_h"
}

abs() { local d=$(($1 - $2)); printf '%s' "${d#-}"; }

same_rect() {
	local ax ay aw ah bx by bw bh
	read -r ax ay aw ah <<<"$1"
	read -r bx by bw bh <<<"$2"
	[ -n "${bh:-}" ] || return 1
	[ "$(abs "$ax" "$bx")" -le "$GEOM_TOLERANCE_PX" ] &&
		[ "$(abs "$ay" "$by")" -le "$GEOM_TOLERANCE_PX" ] &&
		[ "$(abs "$aw" "$bw")" -le "$GEOM_TOLERANCE_PX" ] &&
		[ "$(abs "$ah" "$bh")" -le "$GEOM_TOLERANCE_PX" ]
}

# mutter applies a frame move on the next frame; poll instead of racing it.
wait_rect() {
	local want=$1 actual _
	for _ in {1..50}; do
		actual=$(window_rect) && same_rect "$actual" "$want" && return 0
		sleep 0.1
	done
	return 1
}

wait_until() {
	local _
	for _ in {1..50}; do
		"$@" && return 0
		sleep 0.1
	done
	return 1
}

# --- the run ----------------------------------------------------------------

repo_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
today=$(date -u +%Y-%m-%d)
gnome_version=$(gnome-shell --version 2>/dev/null | awk '{print $NF}')
gnome_version=${gnome_version:-unknown}
gnome_release=${gnome_version%%.*}
case "$(uname -m)" in
x86_64) arch=x64 ;;
aarch64 | arm64) arch=arm64 ;;
*) arch=$(uname -m) ;;
esac
tiler_version=$("$TILER_BIN" --version 2>&1 | head -n 1)

# A matrix cell is a real GNOME Wayland session; every other answer is the wrong run.
if [ "${XDG_SESSION_TYPE:-}" != wayland ]; then
	fail session "XDG_SESSION_TYPE is \"${XDG_SESSION_TYPE:-unset}\"; run this in a GNOME Wayland session"
fi
record session ok "wayland, ${XDG_CURRENT_DESKTOP:-unknown desktop}"

if helper_running; then
	record install ok "helper already active"
else
	run_tiler install-helper --yes
	case $tiler_status in
	0) record install ok "installed and running" ;;
	3)
		# Exit 3 covers two states: the shell has not scanned the new extension yet (a relogin fixes
		# it), and `org.gnome.shell` not writable (a relogin never will). Only the first is resumable.
		printf 'gnome-matrix: %s\n' "$tiler_out" >&2
		if grep -q 'shell restart required' <<<"$tiler_out"; then
			printf '  log out and back in, then run this script again to finish the cell.\n' >&2
			exit 3
		fi
		fail install "tiler install-helper --yes exited 3: $tiler_out"
		;;
	*) fail install "tiler install-helper --yes exited $tiler_status: $tiler_out" ;;
	esac
fi

run_tiler doctor
[ $tiler_status -eq 0 ] || fail doctor "tiler doctor exited $tiler_status: $(detail "$tiler_out")"
record doctor ok "exit 0"

monitor=$(monitor_fields)
read -r mon_x mon_y mon_w mon_h work_x work_y work_w work_h <<<"$(printf '%s %s %s %s %s %s %s %s' \
	"$(num "$monitor" x)" "$(num "$monitor" y)" "$(num "$monitor" width)" "$(num "$monitor" height)" \
	"$(num "$monitor" workX)" "$(num "$monitor" workY)" "$(num "$monitor" workW)" "$(num "$monitor" workH)")"
[ -n "${work_h:-}" ] && [ "$work_h" -gt 0 ] ||
	fail monitors "no usable work area from GetMonitors: $(detail "$(helper_json GetMonitors)")"

# The window under test: any resizable window, focused by its own launch.
"$WINDOW_CMD" >/dev/null 2>&1 &
window_pid=$!
trap 'kill "$window_pid" 2>/dev/null' EXIT

if ! wait_until window_rect >/dev/null; then
	fail window "no focused window with geometry after launching $WINDOW_CMD (WINDOW_CMD overrides): $(detail "$(helper_json List)")"
fi
record window ok "$WINDOW_CMD focused at $(window_rect)"

for position in "${POSITIONS[@]}"; do
	run_tiler "$position"
	[ $tiler_status -eq 0 ] || fail "position/$position" "tiler $position exited $tiler_status: $(detail "$tiler_out")"
	want=$(expected_rect "$position")
	if ! wait_rect "$want"; then
		fail "position/$position" "expected x/y/w/h $want, helper reports $(window_rect)"
	fi
	record "position/$position" ok "x/y/w/h $want"
done

# `full` must land on the work area, not the monitor: that is the bar exclusion the whole
# wayland-helper design exists for. A machine without a panel cannot prove it, hence skipped.
run_tiler full
[ $tiler_status -eq 0 ] || fail bar-exclusion "tiler full exited $tiler_status: $(detail "$tiler_out")"
wait_rect "$(expected_rect full)" ||
	fail bar-exclusion "full is $(window_rect), work area is $work_w x $work_h at $work_x,$work_y"
if [ "$work_h" -ne "$mon_h" ] || [ "$work_w" -ne "$mon_w" ]; then
	record bar-exclusion ok "full = $work_w x $work_h at $work_x,$work_y, monitor $mon_w x $mon_h: bar excluded"
else
	record bar-exclusion skipped "work area equals the monitor area; no panel to exclude here"
fi

gnome-extensions disable "$EXTENSION_ID" ||
	fail lifecycle-disable "gnome-extensions disable $EXTENSION_ID failed"
wait_until helper_gone ||
	fail lifecycle-disable "the helper still owns $BUS_NAME after disabling $EXTENSION_ID"
record lifecycle-disable ok "$EXTENSION_ID disabled, $BUS_NAME released"

run_tiler full
[ $tiler_status -eq 3 ] ||
	fail lifecycle-disabled-tile "tiler full exited $tiler_status with the helper disabled, expected 3: $(detail "$tiler_out")"
grep -q 'tiler install-helper' <<<"$tiler_out" ||
	fail lifecycle-disabled-tile "exit 3 message carries no remediation: $(detail "$tiler_out")"
record lifecycle-disabled-tile ok "exit 3 with the install-helper remediation"

run_tiler doctor
[ $tiler_status -eq 7 ] ||
	fail lifecycle-disabled-doctor "tiler doctor exited $tiler_status with the helper disabled, expected 7: $(detail "$tiler_out")"
grep -q "gnome-extensions enable $EXTENSION_ID" <<<"$tiler_out" ||
	fail lifecycle-disabled-doctor "the red helper row carries no enable remediation: $(detail "$tiler_out")"
record lifecycle-disabled-doctor ok "exit 7 with the enable remediation"

gnome-extensions enable "$EXTENSION_ID" ||
	fail lifecycle-enable "gnome-extensions enable $EXTENSION_ID failed"
wait_until helper_running ||
	fail lifecycle-enable "$BUS_NAME is not back after re-enabling $EXTENSION_ID"
record lifecycle-enable ok "$EXTENSION_ID enabled, $BUS_NAME back"

if ! wait_until doctor_clean; then
	run_tiler doctor
	fail lifecycle-doctor "tiler doctor exited $tiler_status after re-enabling: $(detail "$tiler_out")"
fi
record lifecycle-doctor ok "back to exit 0"

run_tiler install-helper --remove
[ $tiler_status -eq 0 ] || fail remove "tiler install-helper --remove exited $tiler_status: $(detail "$tiler_out")"
record remove ok "helper removed, consent kept"

finish
