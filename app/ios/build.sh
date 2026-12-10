#!/usr/bin/env bash
# Builds the iOS app with xtool (Linux, WSL or macOS). See ../IOS.md.
#   ./build.sh                  debug build            -> xtool/Floorboard.app  ("Floorboard Alpha Debug")
#   ./build.sh release          release build          -> xtool/Floorboard.app  ("Floorboard Alpha")
#   ./build.sh release install  the same, and put it on the connected iPhone (needs a finished `xtool setup`)
set -euo pipefail
cd "$(dirname "$0")"
config=${1:-debug}; action=${2:-build}
case "$config:$action" in debug:build|debug:install|release:build|release:install) ;; *) sed -n '2,5p' "$0"; exit 2 ;; esac
(cd Core && swift test --quiet)
# Info.plist carries the debug name, so that a plain `xtool dev` is labelled correctly.
if [ "$config" = release ]; then
  cp Info.plist .Info.plist.orig
  trap 'mv -f .Info.plist.orig Info.plist' EXIT
  sed -i.tmp 's/Floorboard Alpha Debug/Floorboard Alpha/' Info.plist && rm -f Info.plist.tmp
fi
xtool dev build -c "$config"
# A wrong SDK version in the binary builds and runs, but in compatibility mode (see Package.swift).
python3 - <<'PY'
import plistlib, struct, sys
app = "xtool/Floorboard.app/"
want = plistlib.load(open(app + "Info.plist", "rb"))["DTPlatformVersion"]
b = open(app + "Floorboard", "rb").read()
at, got = 32, None
for _ in range(struct.unpack_from("<I", b, 16)[0]):
    cmd, size = struct.unpack_from("<II", b, at)
    if cmd == 0x32:  # LC_BUILD_VERSION
        v = struct.unpack_from("<I", b, at + 16)[0]
        got = f"{v >> 16}.{v >> 8 & 255}"
    at += size
if got != want:
    sys.exit(f"The binary says SDK {got}, expected {want}: iPhone Duo would show it in compatibility mode.")
print(f"Built {app} for SDK {got}")
PY
if [ "$action" = install ]; then xtool dev run -c "$config"; fi
