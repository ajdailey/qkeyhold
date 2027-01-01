#!/usr/bin/env bash
# Runs dist/bundle/<target> in docker/new-font with fonts that the system has not
# read yet, as after the user installed one. The program then reads them itself,
# and would end with "free(): invalid pointer" if the system's text library came
# before the toolkit's.
set -euo pipefail
cd "$(dirname "$0")/../.."

image=qkeyhold-new-font
docker build -q -t "$image" docker/new-font
docker run --rm --network none --user "$(id -u):$(id -g)" -v "$PWD:/work:ro" -w /work \
    "$image" docker/new-font/run.sh "$1"
echo "check-new-font: passed"
