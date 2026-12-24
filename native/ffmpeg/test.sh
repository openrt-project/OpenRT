#!/usr/bin/env bash
# Runs the check of one built set on the system it is for: the libraries of the one archive beside the program of the other.
# usage: test.sh <libraries.tar.gz> <check.tar.gz>
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
# Read from standard input, because the tar of Git for Windows takes "D:" in a file name for another computer.
tar -xzf - -C "$work" <"$1"
tar -xzf - -C "$work" <"$2"
cp -R "$here/videos" "$here/formats.txt" "$work/"
cd "$work"
./ffmpeg-check videos formats.txt
