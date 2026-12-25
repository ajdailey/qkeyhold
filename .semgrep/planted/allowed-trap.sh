#!/usr/bin/env bash
# The rule shell-temp reads a whole file, so its allowed form needs a file of its own.
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
use "$folder"
