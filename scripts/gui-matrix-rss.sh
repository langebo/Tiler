#!/usr/bin/env bash
# TL-506 Run 1: the Wayland × x64 GUI matrix cell (docs/features/settings-dialog.md ## Manual
# matrix). One command, three proofs, one verdict:
#
#  - isolation: the product talks to a *named* dconf database (`DCONF_PROFILE`), never to the
#    caller's `~/.config/dconf/user`. Proven before the product starts (canary write read back
#    under the profile, absent from the caller env) and after it exits (real db sha256 identical).
#    A failed proof aborts before the product runs; a changed real db voids the run.
#  - stability: `tiler gui --cycles 50` — no crash, VmRSS sampled every 100 ms, and no quintile
#    median more than 2 MiB above the first quintile's (the GC-noise rule).
#  - defect A: the run writes settings under the isolated profile every 100 ms, so dconf delivers
#    change notifications to every live `GSettings` wrapper; a dead wrapper prints gircore's
#    "obsolete dotnet instance" warning. Zero such warnings in the captured output is the pass.
#
# The named database is how the private-bus plan was substituted: this host has no `dbus-daemon`
# and no `dbus-run-session` (dbus-broker refuses to run standalone), so a private dconf-service
# cannot be started; the named db isolates the *settings data* instead and is verified by hash.
#
# Usage: bash scripts/gui-matrix-rss.sh ./out/tiler
# Test seam: TL506_RSS_SAMPLES=<file> supplies the VmRSS curve instead of /proc (tests only).
set -uo pipefail

BINARY=${1:?usage: gui-matrix-rss.sh <tiler-binary>}
if [ ! -x "$BINARY" ]; then
	printf 'gui-matrix-rss.sh: %s is not an executable file\n' "$BINARY" >&2
	exit 1
fi
case $BINARY in
/*) ;;
*) BINARY=$(pwd)/$BINARY ;;
esac

# A unique name per run: the dconf-service caches a database by name, so reusing one after its
# file was deleted serves a stale cache (measured: the canary of the next run vanished). The name
# becomes part of a D-Bus name, so underscores only — a dash aborts the dconf CLI.
DB_NAME=tl506run_$(date +%Y%m%d_%H%M%S)_$$
CONFIG_HOME=${XDG_CONFIG_HOME:-$HOME/.config}
REAL_DB=$CONFIG_HOME/dconf/user
ISO_DB=$CONFIG_HOME/dconf/$DB_NAME
RUN_DIR=$(mktemp -d "${TMPDIR:-/tmp}/tl506-run-$(date +%Y%m%d-%H%M%S).XXXXXX") || exit 1
PROFILE=$RUN_DIR/dconf-profile
OUT=$RUN_DIR/product.log
RSS_CSV=$RUN_DIR/rss.csv
RSS_LIMIT_KIB=2048

# The host's own profile is the built-in `user-db:user` (no /etc/dconf/profile/user, none in
# ~/.config), so the isolated profile differs from a real session only in the user db's name.
printf 'user-db:%s\n' "$DB_NAME" > "$PROFILE" || exit 1

proof_failed() {
	printf 'ISOLATION PROOF FAILED: %s\n' "$1" >&2
	printf 'nothing was run; run dir kept: %s\n' "$RUN_DIR" >&2
	exit 2
}

hash_of() {
	if [ -f "$1" ]; then
		sha256sum "$1" | cut -d' ' -f1
	else
		printf 'absent'
	fi
}

child_dconf() { DCONF_PROFILE=$PROFILE dconf "$@"; }
real_dconf() { env -u DCONF_PROFILE dconf "$@"; }

REAL_HASH_BEFORE=$(hash_of "$REAL_DB")
real_dconf dump / > "$RUN_DIR/real-before.dconf" 2>/dev/null || true

# --- isolation proof, before any product interaction -------------------------------------------
[ -e "$ISO_DB" ] && proof_failed "the run database $ISO_DB already exists; a run must start clean"
child_dconf write /tl506/canary true 2>/dev/null \
	|| proof_failed "dconf write through the isolated profile failed"
child_dconf dump / | grep -q '^canary=true$' \
	|| proof_failed "the canary write is not visible under the isolated profile"
if real_dconf dump / | grep -q 'canary'; then
	proof_failed "the caller-env dconf sees the canary; the profile is not isolated"
fi
[ "$(hash_of "$REAL_DB")" = "$REAL_HASH_BEFORE" ] \
	|| proof_failed "the canary write changed $REAL_DB"
printf 'isolation proof: canary visible under the isolated profile, %s unchanged by it\n' "$REAL_DB"

# --- the 50-cycle run ---------------------------------------------------------------------------
: > "$RSS_CSV"
if [ -n "${TL506_RSS_SAMPLES:-}" ]; then
	cp "$TL506_RSS_SAMPLES" "$RSS_CSV"
fi
DCONF_PROFILE=$PROFILE "$BINARY" gui --cycles 50 > "$OUT" 2>&1 &
PRODUCT_PID=$!
START_MS=$(date +%s%3N)
tick=0
while kill -0 "$PRODUCT_PID" 2>/dev/null; do
	if [ -z "${TL506_RSS_SAMPLES:-}" ]; then
		rss=$(awk '/^VmRSS:/ {print $2}' "/proc/$PRODUCT_PID/status" 2>/dev/null)
		[ -n "$rss" ] && printf '%s,%s\n' "$(($(date +%s%3N) - START_MS))" "$rss" >> "$RSS_CSV"
	fi
	# A settings write nobody asked this process for: dconf delivers it to every live wrapper.
	child_dconf write /tl506/churn "$tick" 2>/dev/null || true
	tick=$((tick + 1))
	sleep 0.1
done
wait "$PRODUCT_PID"
PRODUCT_EXIT=$?

child_dconf dump / > "$RUN_DIR/isolated-after.dconf" 2>/dev/null || true

# The doctor paste is evidence, not a pass condition: the isolated profile has no Tiler entries
# by design, and the helper rows report the live bus.
DCONF_PROFILE=$PROFILE "$BINARY" doctor > "$RUN_DIR/doctor.txt" 2>&1
DOCTOR_EXIT=$?

rm -f "$ISO_DB"
REAL_HASH_AFTER=$(hash_of "$REAL_DB")

# --- verdict inputs -----------------------------------------------------------------------------
verdict=pass
note() {
	printf '%s\n' "$1"
	verdict=fail
}

FIRST_FRAME=$(sed -n 's/^first-frame-ms //p' "$OUT" | head -1)
if [ "$PRODUCT_EXIT" -ne 0 ]; then
	note "50-cycle run: fail (exit $PRODUCT_EXIT)"
else
	printf '50-cycle run: exit 0, first-frame-ms %s\n' "${FIRST_FRAME:-missing}"
fi
[ -n "$FIRST_FRAME" ] || note "first-frame-ms missing from the product output"

WARNINGS=$(grep -c 'gircore-WARNING' "$OUT" 2>/dev/null)
WARNINGS=${WARNINGS:-0}
if [ "$WARNINGS" -ne 0 ]; then
	note "wrapper lifetime: fail ($WARNINGS gircore warning(s), see $OUT)"
else
	printf 'wrapper lifetime: 0 gircore warnings in the captured output\n'
fi

SAMPLES=$(wc -l < "$RSS_CSV")
RSS_VERDICT=$(awk -F, -v limit="$RSS_LIMIT_KIB" '
	{ v[NR] = $2 }
	END {
		n = NR
		if (n < 5) { printf "fail|too few samples (%d)", n; exit }
		for (q = 0; q < 5; q++) {
			from = int(q * n / 5) + 1
			to = int((q + 1) * n / 5)
			m = 0
			for (i = from; i <= to; i++) s[++m] = v[i]
			for (i = 2; i <= m; i++) {
				x = s[i]; j = i - 1
				while (j >= 1 && s[j] > x) { s[j + 1] = s[j]; j-- }
				s[j + 1] = x
			}
			med[q] = (m % 2) ? s[(m + 1) / 2] : (s[m / 2] + s[m / 2 + 1]) / 2
			curve = curve (q ? " " : "") med[q]
		}
		ok = 1
		for (q = 1; q < 5; q++) if (med[q] - med[0] > limit) ok = 0
		printf "%s|%s", (ok ? "pass" : "fail"), curve
	}' "$RSS_CSV")
RSS_OK=${RSS_VERDICT%%|*}
RSS_CURVE=${RSS_VERDICT#*|}
if [ "$RSS_OK" != pass ]; then
	note "RSS: fail, quintile medians (KiB): $RSS_CURVE, limit ${RSS_LIMIT_KIB} KiB above the first (see $RSS_CSV)"
else
	printf 'RSS: pass, %s samples, quintile medians (KiB): %s, limit %s KiB above the first\n' \
		"$SAMPLES" "$RSS_CURVE" "$RSS_LIMIT_KIB"
fi
printf 'RSS curve: %s\n' "$RSS_CSV"

if [ "$REAL_HASH_AFTER" != "$REAL_HASH_BEFORE" ]; then
	real_dconf dump / > "$RUN_DIR/real-after.dconf" 2>/dev/null || true
	printf 'VOID: %s changed during the run (before %s, after %s)\n' \
		"$REAL_DB" "$REAL_HASH_BEFORE" "$REAL_HASH_AFTER"
	diff -u "$RUN_DIR/real-before.dconf" "$RUN_DIR/real-after.dconf" | sed -n '1,40p'
	note "isolation: the real db changed during the run; the run is void, rerun it"
else
	printf 'isolation: %s sha256 %s before and after the run\n' "$REAL_DB" "$REAL_HASH_AFTER"
fi
printf 'isolation: isolated db %s deleted; its final contents are in %s\n' \
	"$ISO_DB" "$RUN_DIR/isolated-after.dconf"

printf 'doctor: exit %s (isolated, fresh profile), output %s\n' "$DOCTOR_EXIT" "$RUN_DIR/doctor.txt"
printf '%s\n' '--- doctor paste ---'
cat "$RUN_DIR/doctor.txt"
printf '%s\n' '--- end doctor paste ---'

printf 'verdict: %s\n' "$verdict"
printf 'run dir: %s\n' "$RUN_DIR"
[ "$verdict" = pass ]
