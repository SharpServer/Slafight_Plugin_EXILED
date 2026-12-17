#!/usr/bin/env bash
# Builds target/FilmmakerStudio-<version>-x86_64.AppImage from a release build.
# Needs MeowLib checked out next to this repository (../MeowLib from the repo root).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
MEOWLIB="${MEOWLIB:-$ROOT/../../../MeowLib}"

VERSION="$(sed -n 's/^version = "\(.*\)"/\1/p' Cargo.toml | head -1)"
OUT_DIR="$ROOT/target"

cargo build --release
APP_ID=slafight-filmmaker-studio APP_NAME=FilmmakerStudio \
    BINS=target/release/slafight-filmmaker-studio MAIN_BIN=slafight-filmmaker-studio \
    DESKTOP=packaging/slafight-filmmaker-studio.desktop \
    ICON_PNG=packaging/slafight-filmmaker-studio.png ICON_SVG=packaging/slafight-filmmaker-studio.svg \
    VERSION="$VERSION" OUT_DIR="$OUT_DIR" APPIMAGE_EMBED_VERSION=0 \
    "$MEOWLIB/packaging/build-appimage.sh"

# Point ~/.local/share/applications/slafight-filmmaker-studio.desktop at the build just made.
"$OUT_DIR/FilmmakerStudio-$VERSION-x86_64.AppImage" --register-desktop || echo "desktop registration skipped"
