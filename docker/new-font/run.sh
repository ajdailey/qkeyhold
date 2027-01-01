#!/usr/bin/env bash
# Runs check-bundle.sh in the container of check-new-font.sh, with a font list of
# its own that is empty.
set -euo pipefail

HOME=$(mktemp -d)
trap 'rm -rf "$HOME"' EXIT
FONTCONFIG_FILE="$HOME/fonts.conf"
export HOME FONTCONFIG_FILE
cat >"$FONTCONFIG_FILE" <<CONF
<fontconfig>
  <dir>/usr/share/fonts</dir>
  <include ignore_missing="yes">/etc/fonts/conf.d</include>
  <cachedir>$HOME/list</cachedir>
</fontconfig>
CONF
xvfb-run -a -s "-screen 0 1280x1024x24 -noreset" .github/scripts/check-bundle.sh "$1"
if [ -z "$(ls "$HOME/list")" ]; then
    echo "check-new-font: the program has read no font" >&2
    exit 1
fi
