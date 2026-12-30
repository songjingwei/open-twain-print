#!/usr/bin/env bash
set -euo pipefail

OUTPUT_DIR="artifacts"
RID=""
SKIP_FRONTEND_BUILD=0

usage() {
  cat <<'EOF'
Usage: package-linux.sh [options]
  --rid <linux-x64|linux-arm64|all>   Target runtime identifier (default: current arch)
  --output-dir <path>                 Output directory (default: artifacts)
  --skip-frontend-build               Skip pnpm build
  -h, --help                          Show this help

Linux zip is Agent + MyGo desktop (HTTP/WS only). Scanner/print drivers are not productized on Linux.
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid) RID="$2"; shift 2 ;;
    --output-dir) OUTPUT_DIR="$2"; shift 2 ;;
    --skip-frontend-build) SKIP_FRONTEND_BUILD=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 1 ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$REPO_ROOT"

if [[ "$OUTPUT_DIR" != /* ]]; then
  OUTPUT_DIR="$REPO_ROOT/$OUTPUT_DIR"
fi

if [[ -z "$RID" ]]; then
  case "$(uname -m)" in
    x86_64) RID="linux-x64" ;;
    aarch64|arm64) RID="linux-arm64" ;;
    *) echo "Unknown architecture $(uname -m); pass --rid." >&2; exit 1 ;;
  esac
fi

if [[ "$SKIP_FRONTEND_BUILD" -eq 0 ]]; then
  echo "Building frontend (pnpm build)..."
  pnpm build
else
  echo "Skipping frontend build."
fi

resolve_packaged_version() {
  if [[ -n "${OTP_APP_VERSION:-}" ]]; then
    echo "${OTP_APP_VERSION#v}"
    return
  fi
  if git -C "$REPO_ROOT" describe --tags --match 'v[0-9]*' --abbrev=0 >/dev/null 2>&1; then
    git -C "$REPO_ROOT" describe --tags --match 'v[0-9]*' --abbrev=0 | sed 's/^v//'
    return
  fi
  echo "0.0.0"
}

PACKAGE_VERSION="$(resolve_packaged_version)"
PUBLISH_PROPS=(-p:Version="$PACKAGE_VERSION" -p:InformationalVersion="$PACKAGE_VERSION")

echo "Packaging version $PACKAGE_VERSION"

package_one() {
  local target_rid="$1"
  local publish_dir="$OUTPUT_DIR/$target_rid/OpenTwainPrint"
  local zip_path="$OUTPUT_DIR/OpenTwainPrint-${target_rid}.zip"
  local headless_dir="$OUTPUT_DIR/${target_rid}-headless/OpenTwainPrint"
  local headless_zip="$OUTPUT_DIR/OpenTwainPrint-${target_rid}-headless.zip"

  rm -rf "$publish_dir"
  mkdir -p "$publish_dir"

  echo "Publishing OpenTwainPrint.Agent (net10.0, $target_rid, self-contained)..."
  dotnet publish "$REPO_ROOT/src/OpenTwainPrint.Agent" \
    -c Release \
    -f net10.0 \
    -r "$target_rid" \
    --self-contained \
    -o "$publish_dir" \
    "${PUBLISH_PROPS[@]}"

  local goarch="amd64"
  if [[ "$target_rid" == "linux-arm64" ]]; then
    goarch="arm64"
  fi
  echo "Building MyGo desktop shell beside Agent ($publish_dir/desktop)..."
  bash "$REPO_ROOT/tools/build-desktop.sh" linux "$goarch" "$publish_dir/desktop"

  bash "$REPO_ROOT/tools/strip-publish-dir.sh" "$publish_dir"

  cp "$REPO_ROOT/LICENSE" "$publish_dir/"
  cp "$REPO_ROOT/NOTICE" "$publish_dir/"
  cp "$REPO_ROOT/THIRD-PARTY-NOTICES.md" "$publish_dir/"
  chmod +x "$publish_dir/OpenTwainPrint.Agent" \
           "$publish_dir/desktop/opentwainprint-desktop"

  for required in \
    "$publish_dir/OpenTwainPrint.Agent" \
    "$publish_dir/desktop/opentwainprint-desktop" \
    "$publish_dir/wwwroot/index.html" \
    "$publish_dir/LICENSE" \
    "$publish_dir/NOTICE" \
    "$publish_dir/THIRD-PARTY-NOTICES.md"; do
    if [[ ! -f "$required" ]]; then
      echo "Missing required file: $required" >&2
      exit 1
    fi
  done

  mkdir -p "$OUTPUT_DIR"
  rm -f "$zip_path"
  (cd "$(dirname "$publish_dir")" && zip -qr "$zip_path" "$(basename "$publish_dir")")

  local size_bytes
  size_bytes="$(wc -c < "$zip_path" | tr -d ' ')"
  echo "Package: $zip_path ($size_bytes bytes)"

  rm -rf "$headless_dir"
  mkdir -p "$headless_dir"
  cp -R "$publish_dir/." "$headless_dir/"
  rm -rf "$headless_dir/desktop"
  rm -f "$headless_zip"
  (cd "$(dirname "$headless_dir")" && zip -qr "$headless_zip" "$(basename "$headless_dir")")
  size_bytes="$(wc -c < "$headless_zip" | tr -d ' ')"
  echo "Package: $headless_zip ($size_bytes bytes)"
}

if [[ "$RID" == "all" ]]; then
  package_one "linux-x64"
  package_one "linux-arm64"
else
  package_one "$RID"
fi
