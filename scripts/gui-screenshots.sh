#!/usr/bin/env bash
# TL-507: the settings dialog's before/after screenshot pair (docs/features/settings-dialog.md
# ## Screenshots). One command, no manual crop, both themes:
#
#   scripts/gui-screenshots.sh ./out/tiler after
#
# The capture is the dialog's own test-only `--screenshot <path>` flag: it renders the presented
# window through GTK and writes the PNG itself. A D-Bus capture is not available — GNOME Shell 51
# answers `org.gnome.Shell.Screenshot` with "ScreenshotWindow is not allowed" for ordinary clients
# — so this needs no shell service, no portal permission and no X11 (a Wayland session and GTK4
# only).
#
# Output: screenshots/<label>-light.png and screenshots/<label>-dark.png, both gitignored — attach
# them to the PR, do not commit them. Any failure (no PNG, unparsable PNG, implausible size, a
# non-zero exit) aborts with a non-zero exit instead of leaving a bad image behind.
set -uo pipefail

BINARY=${1:?usage: gui-screenshots.sh <tiler-binary> <label>}
LABEL=${2:?usage: gui-screenshots.sh <tiler-binary> <label>}
if [ ! -x "$BINARY" ]; then
	printf 'gui-screenshots.sh: %s is not an executable file\n' "$BINARY" >&2
	exit 1
fi
case $BINARY in
/*) ;;
*) BINARY=$(pwd)/$BINARY ;;
esac
case $LABEL in
*[!A-Za-z0-9._-]* | '')
	printf 'gui-screenshots.sh: label %s has to be one plain word\n' "$LABEL" >&2
	exit 1
	;;
esac

if [ "${XDG_SESSION_TYPE:-}" != wayland ] || [ -z "${WAYLAND_DISPLAY:-}" ]; then
	printf 'gui-screenshots.sh: needs a Wayland session (XDG_SESSION_TYPE=wayland, WAYLAND_DISPLAY set); this is %s / %s\n' \
		"${XDG_SESSION_TYPE:-unset}" "${WAYLAND_DISPLAY:-unset}" >&2
	exit 1
fi

# The nominal window is Layout.WINDOW_WIDTH×WINDOW_HEIGHT (400×520); the real size is the content's
# natural one, and a scale > 1 doubles it. Bounds, not equality: 300..2000 px per side accepts every
# real dialog and rejects a desktop-sized capture or a stray image.
MIN_PIXELS=300
MAX_PIXELS=2000

DIR=screenshots
mkdir -p "$DIR" || exit 1

fail() {
	printf 'gui-screenshots.sh: %s\n' "$1" >&2
	exit 2
}

shot() {
	local theme=$1
	local out=$DIR/$LABEL-$theme.png
	local log=$DIR/$LABEL-$theme.log
	rm -f "$out" "$log"
	printf 'gui-screenshots.sh: %s\n' "$out"

	# The dialog writes the PNG ~3 s after its first frame (the status gather's settle) and quits.
	GTK_THEME="Adwaita:$theme" timeout 60 "$BINARY" gui --screenshot "$out" > "$log" 2>&1
	local status=$?
	if [ "$status" -ne 0 ]; then
		printf 'gui-screenshots.sh: the dialog exited %s; its log:\n' "$status" >&2
		cat "$log" >&2
		fail "no screenshot for the $theme theme"
	fi
	if ! grep -q '^first-frame-ms ' "$log"; then
		cat "$log" >&2
		fail "the $theme run never reached its first frame"
	fi
	grep -E '^(first-frame-ms|screenshot) ' "$log"

	[ -s "$out" ] || fail "$out is missing or empty"
	local dims width height
	dims=$(file -b "$out")
	width=$(printf '%s\n' "$dims" | sed -n 's/^PNG image data, \([0-9][0-9]*\) x \([0-9][0-9]*\).*/\1/p')
	height=$(printf '%s\n' "$dims" | sed -n 's/^PNG image data, \([0-9][0-9]*\) x \([0-9][0-9]*\).*/\2/p')
	if [ -z "$width" ] || [ -z "$height" ]; then
		fail "$out is not a PNG: $dims"
	fi
	if [ "$width" -lt "$MIN_PIXELS" ] || [ "$height" -lt "$MIN_PIXELS" ] ||
		[ "$width" -gt "$MAX_PIXELS" ] || [ "$height" -gt "$MAX_PIXELS" ]; then
		fail "$out is $width×$height px, which is not the settings window"
	fi

	rm -f "$log"
	printf 'gui-screenshots.sh: %s ok (%s×%s)\n' "$out" "$width" "$height"
}

shot light
shot dark
printf 'gui-screenshots.sh: pair done — %s/%s-{light,dark}.png\n' "$DIR" "$LABEL"
