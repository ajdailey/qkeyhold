#!/usr/bin/env bash
# Xvfb, xwininfo and the X11 libraries Avalonia loads, setfacl (acl) and
# dbus-daemon for the tests, on a Linux runner.
set -euo pipefail

"$(dirname "$0")/apt-update.sh"
sudo apt-get install -y --no-install-recommends \
    xvfb xauth x11-utils libx11-6 libice6 libsm6 libxi6 libxcursor1 libxext6 \
    libxrandr2 libfontconfig1 fonts-dejavu-core acl dbus-daemon
