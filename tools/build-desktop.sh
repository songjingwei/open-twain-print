#!/usr/bin/env bash
# Cross-compile the MyGo office shell into dest as OpenTwainPrint.Desktop[.exe].
# Usage: build-desktop.sh <goos> <goarch> <dest-dir>
set -euo pipefail

if [[ $# -lt 3 ]]; then
  echo "Usage: $0 <goos> <goarch> <dest-dir>" >&2
  exit 1
fi

GOOS_VAL="$1"
GOARCH_VAL="$2"
DEST="$3"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
SRC="$REPO_ROOT/src/desktop"
if [[ "$DEST" != /* ]]; then
  DEST="$REPO_ROOT/$DEST"
fi
DEST="$(cd "$DEST" 2>/dev/null && pwd || (mkdir -p "$DEST" && cd "$DEST" && pwd))"

mkdir -p "$DEST"
BIN="OpenTwainPrint.Desktop"
LINKER_FLAGS="-s -w"
if [[ "$GOOS_VAL" == "windows" ]]; then
  BIN="OpenTwainPrint.Desktop.exe"
  LINKER_FLAGS+=" -H=windowsgui"
fi

echo "Building desktop shell ($GOOS_VAL/$GOARCH_VAL) -> $DEST/$BIN"
(
  cd "$SRC"
  CGO_ENABLED=0 GOOS="$GOOS_VAL" GOARCH="$GOARCH_VAL" go build -trimpath -ldflags="$LINKER_FLAGS" -o "$DEST/$BIN" .
)
chmod +x "$DEST/$BIN" 2>/dev/null || true
