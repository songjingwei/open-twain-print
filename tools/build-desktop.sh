#!/usr/bin/env bash
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
exec node "$repo/tools/build-desktop.mjs" "$@"
