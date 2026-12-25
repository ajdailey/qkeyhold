#!/usr/bin/env bash
# Fails when a view holds user-facing text. Text belongs in
# qkeyhold-app/src/I18n/Messages.resx, read through Messages. Digits,
# punctuation and bindings pass.
set -euo pipefail
cd "${1:-$(dirname "$0")/..}"

names='Text|Header|Content|Title|PlaceholderText|Watermark|Tip|HelpText|AutomationProperties\.Name'
found=0
# An attribute in XAML, then an assignment in C#.
if grep -rnE "[ .](${names})=\"[^\"{]*[A-Za-z]" --include='*.axaml' \
    --exclude-dir=bin --exclude-dir=obj qkeyhold-*/src; then
    found=1
fi
if grep -rnE "\b(${names}) = [\$@]*\"[^\"]*[A-Za-z]" --include='*.cs' \
    --exclude-dir=bin --exclude-dir=obj qkeyhold-*/src; then
    found=1
fi
if [ "$found" -ne 0 ]; then
    echo "check-text: move the text above to Messages.resx" >&2
    exit 1
fi
