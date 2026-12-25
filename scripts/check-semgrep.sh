#!/usr/bin/env bash
# Runs the rules in .semgrep/: their own test cases, then .semgrep/planted/,
# where a nosemgrep comment must not hide a defect, then the whole tree. Offline: the
# rules are local files, and metrics and the version check are off.
#
# Linux only. The rules read text, so one platform's result holds for all, and
# Semgrep has no build for macOS on x86_64 or Windows on ARM64.
set -euo pipefail
cd "$(dirname "$0")/.."

if [ "$(uname -s)" != Linux ]; then
    echo "check-semgrep: skipped on $(uname -s); the Linux gate runs it"
    exit 0
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

export SEMGREP_ENABLE_VERSION_CHECK=0 SEMGREP_SEND_METRICS=off
# Semgrep's own files; it keeps them in the home folder otherwise.
export SEMGREP_SETTINGS_FILE="$work/settings.yml" SEMGREP_LOG_FILE="$work/semgrep.log"
export SEMGREP_VERSION_CACHE_PATH="$work/version"

fail() {
    echo "check-semgrep: $1" >&2
    exit 1
}

# shellcheck source=tools.env
. scripts/tools.env
command -v semgrep >/dev/null || fail "semgrep not found; run scripts/install-tools.sh DIR, or container.sh --rebuild"
found=$(semgrep --version --metrics=off)
[ "$found" = "$SEMGREP_VERSION" ] || fail "semgrep is $found, not $SEMGREP_VERSION"

rules=$PWD/.semgrep

# Semgrep skips a hidden directory given as a target and then reports success, so
# the tests run from inside it.
(cd .semgrep && semgrep --test --metrics=off --json --quiet . >"$work/tests.json") \
    || {
        cat "$work/tests.json" >&2
        fail "a rule fails its own test cases"
    }
for rule in .semgrep/*.yaml; do
    grep -q "\"$(basename "$rule" .yaml)\"" "$work/tests.json" \
        || fail "$rule ran no test case"
done

scan() {
    report=$1
    shift
    # The default of 5 s for a rule on one file runs out on a busy machine.
    semgrep scan --metrics=off --config "$rules" --disable-nosem --no-git-ignore \
        --timeout 120 --json --output "$report" "$@" >/dev/null 2>"$work/log" \
        || {
            cat "$work/log" >&2
            fail "the scan did not finish"
        }
}

# A copy, because .semgrepignore leaves the original out.
cp -R .semgrep/planted "$work/planted"
(cd "$work/planted" && scan "$work/planted.json" .)
python3 -I scripts/semgrep-report.py "$work/planted.json" --planted \
    || fail "a planted file gave the wrong result"
scan "$work/tree.json" .
python3 -I scripts/semgrep-report.py "$work/tree.json" \
    || fail "repair the findings above"
