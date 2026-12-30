#!/usr/bin/env bash
# Publishes self-contained bundles, with the .NET runtime, into
# dist/bundle/<target>/. Any system publishes every target.
#
#   scripts/publish.sh                   # all six targets
#   scripts/publish.sh linux-x86_64 ...  # the targets named
set -euo pipefail
cd "$(dirname "$0")/.."
umask 022
export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

runtime_id() {
    case "$1" in
        linux-x86_64) echo linux-x64 ;;
        linux-aarch64) echo linux-arm64 ;;
        windows-x86_64) echo win-x64 ;;
        windows-aarch64) echo win-arm64 ;;
        macos-x86_64) echo osx-x64 ;;
        macos-aarch64) echo osx-arm64 ;;
        *)
            echo "publish: unknown target $1" >&2
            return 1
            ;;
    esac
}

if [ $# -eq 0 ]; then
    set -- linux-x86_64 linux-aarch64 windows-x86_64 windows-aarch64 macos-x86_64 macos-aarch64
fi
for target in "$@"; do
    rid=$(runtime_id "$target")
    out="dist/bundle/$target"
    rm -rf "$out"
    dotnet publish qkeyhold-launcher/src/QKeyhold.Launcher.csproj -c Release -r "$rid" \
        --self-contained true -p:DebugType=none -o "$out"
    # The graphics packages carry their debug symbols, 105 MB on Windows.
    find "$out" -name '*.pdb' -delete
    cp LICENSE NOTICE THIRD-PARTY-NOTICES.txt "$out/"
done
# The texts are the same for every system, so one that has Python 3 checks them.
if [ "$(uname)" = Linux ]; then
    scripts/notices.py --check
fi
