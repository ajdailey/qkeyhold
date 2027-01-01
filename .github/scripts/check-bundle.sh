#!/usr/bin/env bash
# Runs dist/bundle/<target> on its own platform: the version prints, and the
# main window opens. Linux looks for the window's title on the display, under
# xvfb-run in CI, and for the program 5 s later; macOS checks that the program is
# still running after 10 s.
set -euo pipefail

target=$1
bundle="dist/bundle/$target"
program="$bundle/qkeyhold"

"$program" --version | grep -E '^QKeyhold [0-9]+\.[0-9]+\.[0-9]+'

work=$(mktemp -d)
log="$work/log"
"$program" --settings "$work/settings" >"$log" 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; rm -rf "$work"' EXIT

fail() {
    echo "check-bundle: $1" >&2
    cat "$log" >&2
    exit 1
}

case "$target" in
    linux-*)
        for _ in $(seq 60); do
            kill -0 "$pid" 2>/dev/null || fail "the program ended before its window opened"
            if xwininfo -root -tree | grep -q '"QKeyhold"'; then
                # The window is there before its first text is drawn.
                sleep 5
                kill -0 "$pid" 2>/dev/null || fail "the program ended after its window opened"
                echo "check-bundle: window open on $(uname -m)"
                exit 0
            fi
            sleep 0.5
        done
        fail "no window within 30 s"
        ;;
    macos-*)
        sleep 10
        kill -0 "$pid" 2>/dev/null || fail "the program ended within 10 s"
        echo "check-bundle: running on $(uname -m)"
        ;;
esac
