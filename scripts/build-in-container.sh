#!/usr/bin/env bash
# Default command of the build container: the gate, then all six bundles into
# dist/. Runs inside the image, from the repository root.
set -euo pipefail
cd "$(dirname "$0")/.."

xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" scripts/check.sh
scripts/publish.sh
