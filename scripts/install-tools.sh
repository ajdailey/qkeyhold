#!/usr/bin/env bash
# Installs Semgrep on Linux, x86_64 or ARM64, into a virtual environment at
# DIR/../lib/qkeyhold-semgrep and links DIR/semgrep to it. scripts/tools.env
# names the version; pip checks every file against semgrep-requirements.txt.
# Needs python3 with venv.
set -euo pipefail
[ $# -eq 1 ] || {
    echo "usage: install-tools.sh DIR" >&2
    exit 2
}
scripts=$(cd "$(dirname "$0")" && pwd)
# shellcheck source=tools.env
. "$scripts/tools.env"
grep -qx "semgrep==${SEMGREP_VERSION} \\\\" "$scripts/semgrep-requirements.txt" || {
    echo "install-tools: semgrep-requirements.txt does not pin semgrep $SEMGREP_VERSION" >&2
    exit 1
}
mkdir -p "$1" "$1/../lib"
dir=$(cd "$1" && pwd)
venv=$(cd "$1/../lib" && pwd)/qkeyhold-semgrep
rm -rf "$venv"
python3 -m venv "$venv"
"$venv/bin/pip" install --quiet --disable-pip-version-check --no-cache-dir \
    --retries 5 --require-hashes --no-deps --only-binary=:all: \
    -r "$scripts/semgrep-requirements.txt"
ln -sf "$venv/bin/semgrep" "$dir/semgrep"
