#!/bin/sh
# ruleid: shell-temp
folder=$(mktemp -d)
use "$folder"
trap 'kill "$pid"' EXIT
