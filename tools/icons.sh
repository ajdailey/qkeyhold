#!/bin/sh
# Renders the icon set from qkeyhold-dist/src/icons/qkeyhold.svg and
# qkeyhold-light.svg. Needs ImageMagick 6 (convert) and Python 3 with Pillow;
# the build uses the committed outputs and needs neither.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
icons="$root/qkeyhold-dist/src/icons"
png="$root/qkeyhold-ui-avalonia/src/icons"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

render() {
    # -strip and the excluded chunks keep dates and tool names out of the PNG.
    convert -background none -density 384 "$1" -resize "$2x$2" -strip \
        -define png:exclude-chunks=date,time,tEXt,zTXt,iTXt "PNG32:$3"
}

for size in 16 24 32 48 64 128 256; do
    render "$icons/qkeyhold.svg" "$size" "$png/qkeyhold-$size.png"
    render "$icons/qkeyhold-light.svg" "$size" "$png/qkeyhold-light-$size.png"
done

convert "$png/qkeyhold-16.png" "$png/qkeyhold-24.png" "$png/qkeyhold-32.png" \
    "$png/qkeyhold-48.png" "$png/qkeyhold-64.png" "$png/qkeyhold-128.png" \
    "$png/qkeyhold-256.png" "$icons/qkeyhold.ico"

render "$icons/qkeyhold.svg" 1024 "$work/qkeyhold-1024.png"
python3 -I - "$work/qkeyhold-1024.png" "$icons/QKeyhold.icns" <<'PY'
import sys
from PIL import Image
Image.open(sys.argv[1]).save(sys.argv[2], format="ICNS")
PY
