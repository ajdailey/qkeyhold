#!/usr/bin/env bash
# Runs the containerized build on Linux and WSL; Windows uses container.bat.
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
    cat <<'USAGE'
usage: container.sh [--rebuild] [command]

  (no command)   the gate, then all six bundles into dist/
  build          same as no command
  check          the gate only; stops after 90 minutes with exit status 124
  shell          an interactive shell in the build image
  <anything>     run verbatim inside the image at the repository root

  --rebuild      rebuild the build image first

environment:
  QKEYHOLD_CONTAINER_ENGINE   docker or podman (default: whichever is on PATH)
USAGE
}

engine="${QKEYHOLD_CONTAINER_ENGINE:-}"
if [ -z "$engine" ]; then
    engine=$(command -v docker || command -v podman) \
        || { echo "container.sh: no docker or podman on PATH" >&2; exit 1; }
fi

rebuild=0
case "${1:-}" in
    --rebuild)
        rebuild=1
        shift
        ;;
    -h | --help)
        usage
        exit 0
        ;;
esac

QKEYHOLD_UID="$(id -u)"
QKEYHOLD_GID="$(id -g)"
export QKEYHOLD_UID QKEYHOLD_GID

if [ "$rebuild" -eq 1 ] || ! "$engine" image inspect qkeyhold-build:local >/dev/null 2>&1; then
    "$engine" compose build build
fi

run=("$engine" compose run --rm)
# compose refuses a TTY when input or output is redirected.
if [ ! -t 0 ] || [ ! -t 1 ]; then
    run+=(-T)
fi
case "${1:-build}" in
    build) exec "${run[@]}" build ;;
    check)
        exec "${run[@]}" build \
            timeout 90m xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" scripts/check.sh
        ;;
    shell) exec "${run[@]}" build bash ;;
    *) exec "${run[@]}" build "$@" ;;
esac
