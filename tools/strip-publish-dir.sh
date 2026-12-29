#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 1 ]]; then
  echo "Usage: strip-publish-dir.sh <publish-dir>" >&2
  exit 1
fi

PATH_DIR="$1"
if [[ ! -d "$PATH_DIR" ]]; then
  echo "Publish directory not found: $PATH_DIR" >&2
  exit 1
fi

removed=0
bytes=0

remove_matches() {
  local pattern="$1"
  while IFS= read -r -d '' file; do
    local size
    size="$(wc -c < "$file" | tr -d ' ')"
    bytes=$((bytes + size))
    removed=$((removed + 1))
    rm -f "$file"
  done < <(find "$PATH_DIR" -type f -name "$pattern" -print0 2>/dev/null || true)
}

remove_matches "*.pdb"
remove_matches "*.mdb"
remove_matches "createdump"
remove_matches "createdump.exe"
remove_matches "mscordaccore.dll"
remove_matches "mscordaccore_*.dll"
remove_matches "mscordbi.dll"
remove_matches "Microsoft.DiaSymReader.Native*.dll"
remove_matches "*.staticwebassets.endpoints.json"
remove_matches "web.config"

if [[ -d "$PATH_DIR/wwwroot" ]]; then
  while IFS= read -r -d '' file; do
    case "$file" in
      *.map|*.map.gz|*.map.br|*.js.gz|*.js.br|*.mjs.gz|*.mjs.br|*.css.gz|*.css.br|*.html.gz|*.html.br)
        size="$(wc -c < "$file" | tr -d ' ')"
        bytes=$((bytes + size))
        removed=$((removed + 1))
        rm -f "$file"
        ;;
    esac
  done < <(find "$PATH_DIR/wwwroot" -type f -print0 2>/dev/null || true)
fi

while IFS= read -r -d '' file; do
  dll="${file%.xml}.dll"
  if [[ -f "$dll" ]]; then
    size="$(wc -c < "$file" | tr -d ' ')"
    bytes=$((bytes + size))
    removed=$((removed + 1))
    rm -f "$file"
  fi
done < <(find "$PATH_DIR" -type f -name "*.xml" -print0 2>/dev/null || true)

awk -v n="$removed" -v b="$bytes" -v p="$PATH_DIR" 'BEGIN { printf "Stripped %d files (%.2f MB) from %s\n", n, b/1024/1024, p }'
