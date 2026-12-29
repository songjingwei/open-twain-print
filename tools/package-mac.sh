#!/usr/bin/env bash
set -euo pipefail

OUTPUT_DIR="artifacts"
RID=""
SKIP_FRONTEND_BUILD=0
SIGN_IDENTITY="${APPLE_SIGN_IDENTITY:-}"
AUTO_SIGN=0
NOTARY_PROFILE="${APPLE_NOTARY_PROFILE:-}"

usage() {
  cat <<'EOF'
Usage: package-mac.sh [options]
  --rid <osx-arm64|osx-x64|all>   Target runtime identifier (default: current Mac arch)
  --output-dir <path>             Output directory (default: artifacts)
  --skip-frontend-build           Skip pnpm build
  --sign-identity <identity>      Apple Developer ID Application signing identity
  --auto-sign                     Auto-detect Developer ID Application identity from local keychain
  --notary-profile <profile>      notarytool keychain profile for Apple notarization
  -h, --help                      Show this help

Environment variables:
  APPLE_SIGN_IDENTITY             Same as --sign-identity
  APPLE_NOTARY_PROFILE            Same as --notary-profile
  APPLE_ID / APPLE_TEAM_ID / APPLE_APP_PASSWORD  Alternative credentials for xcrun notarytool
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid) RID="$2"; shift 2 ;;
    --output-dir) OUTPUT_DIR="$2"; shift 2 ;;
    --skip-frontend-build) SKIP_FRONTEND_BUILD=1; shift ;;
    --sign-identity) SIGN_IDENTITY="$2"; shift 2 ;;
    --auto-sign) AUTO_SIGN=1; shift ;;
    --notary-profile) NOTARY_PROFILE="$2"; shift 2 ;;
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
  if [[ "$(uname -m)" == "x86_64" ]]; then
    RID="osx-x64"
  else
    RID="osx-arm64"
  fi
fi

if [[ "$AUTO_SIGN" -eq 1 && -z "$SIGN_IDENTITY" ]]; then
  if [[ "$(uname -s)" == "Darwin" ]]; then
    SIGN_IDENTITY="$(security find-identity -v -p codesigning | sed -n 's/.*"Developer ID Application: \([^"]*\)".*/Developer ID Application: \1/p' | head -n 1 || true)"
    if [[ -n "$SIGN_IDENTITY" ]]; then
      echo "Auto-detected signing identity: $SIGN_IDENTITY"
    else
      echo "Warning: --auto-sign requested but no 'Developer ID Application' certificate found in keychain." >&2
    fi
  else
    echo "Warning: --auto-sign is only supported on macOS." >&2
  fi
fi

if [[ "$SKIP_FRONTEND_BUILD" -eq 0 ]]; then
  echo "Building frontend (pnpm build)..."
  pnpm build
else
  echo "Skipping frontend build."
fi

ENTITLEMENTS="$REPO_ROOT/tools/entitlements-mac.plist"

sign_directory() {
  local target_dir="$1"
  if [[ -z "$SIGN_IDENTITY" ]]; then
    return 0
  fi
  if [[ "$(uname -s)" != "Darwin" ]]; then
    echo "Error: code signing requires macOS." >&2
    exit 1
  fi

  echo "Signing binaries in $target_dir with: $SIGN_IDENTITY"
  # Sign native libraries first, then the main executable.
  while IFS= read -r -d '' lib; do
    codesign --force --options runtime --timestamp --sign "$SIGN_IDENTITY" "$lib"
  done < <(find "$target_dir" -type f \( -name "*.dylib" -o -name "*.so" \) -print0)

  codesign --force --options runtime --timestamp \
    --entitlements "$ENTITLEMENTS" \
    --sign "$SIGN_IDENTITY" \
    "$target_dir/OpenTwainPrint.Agent"

  if [[ ! -f "$target_dir/desktop/OpenTwainPrint.Desktop" ]]; then
    echo "Missing desktop executable to sign: $target_dir/desktop/OpenTwainPrint.Desktop" >&2
    exit 1
  fi
  codesign --force --options runtime --timestamp \
    --entitlements "$ENTITLEMENTS" \
    --sign "$SIGN_IDENTITY" \
    "$target_dir/desktop/OpenTwainPrint.Desktop"

  codesign --verify --deep --strict --verbose=2 "$target_dir/OpenTwainPrint.Agent"
  codesign --verify --deep --strict --verbose=2 "$target_dir/desktop/OpenTwainPrint.Desktop"
  echo "Code signature verified (Agent + Desktop)."
}

notarize_archive() {
  local archive_path="$1"
  if [[ "$(uname -s)" != "Darwin" ]]; then
    return 0
  fi
  if [[ -n "$NOTARY_PROFILE" ]]; then
    echo "Submitting $archive_path for notarization (profile: $NOTARY_PROFILE)..."
    xcrun notarytool submit "$archive_path" --keychain-profile "$NOTARY_PROFILE" --wait
  elif [[ -n "${APPLE_ID:-}" && -n "${APPLE_TEAM_ID:-}" && -n "${APPLE_APP_PASSWORD:-}" ]]; then
    echo "Submitting $archive_path for notarization (Apple ID)..."
    xcrun notarytool submit "$archive_path" \
      --apple-id "$APPLE_ID" \
      --team-id "$APPLE_TEAM_ID" \
      --password "$APPLE_APP_PASSWORD" \
      --wait
  fi
}

resolve_packaged_version() {
  if [[ -n "${OTP_APP_VERSION:-}" ]]; then
    echo "${OTP_APP_VERSION#v}"
    return
  fi
  if git -C "$REPO_ROOT" describe --tags --abbrev=0 >/dev/null 2>&1; then
    git -C "$REPO_ROOT" describe --tags --abbrev=0 | sed 's/^v//'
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

  echo "Publishing OpenTwainPrint.Desktop beside Agent ($publish_dir/desktop)..."
  dotnet publish "$REPO_ROOT/src/OpenTwainPrint.Desktop" \
    -c Release \
    -f net10.0 \
    -r "$target_rid" \
    --self-contained \
    -o "$publish_dir/desktop" \
    "${PUBLISH_PROPS[@]}"

  bash "$REPO_ROOT/tools/strip-publish-dir.sh" "$publish_dir"

  cp "$REPO_ROOT/LICENSE" "$publish_dir/"
  cp "$REPO_ROOT/NOTICE" "$publish_dir/"
  cp "$REPO_ROOT/THIRD-PARTY-NOTICES.md" "$publish_dir/"
  cp "$REPO_ROOT/tools/install-autostart-mac.sh" "$publish_dir/"
  cp "$REPO_ROOT/tools/uninstall-autostart-mac.sh" "$publish_dir/"
  chmod +x "$publish_dir/OpenTwainPrint.Agent" \
           "$publish_dir/desktop/OpenTwainPrint.Desktop" \
           "$publish_dir/install-autostart-mac.sh" \
           "$publish_dir/uninstall-autostart-mac.sh"

  for required in \
    "$publish_dir/OpenTwainPrint.Agent" \
    "$publish_dir/desktop/OpenTwainPrint.Desktop" \
    "$publish_dir/wwwroot/index.html" \
    "$publish_dir/LICENSE" \
    "$publish_dir/NOTICE" \
    "$publish_dir/THIRD-PARTY-NOTICES.md" \
    "$publish_dir/install-autostart-mac.sh" \
    "$publish_dir/uninstall-autostart-mac.sh"; do
    if [[ ! -f "$required" ]]; then
      echo "Missing required file: $required" >&2
      exit 1
    fi
  done

  sign_directory "$publish_dir"

  mkdir -p "$OUTPUT_DIR"
  rm -f "$zip_path"
  if command -v ditto >/dev/null 2>&1; then
    ditto -c -k --keepParent "$publish_dir" "$zip_path"
  else
    (cd "$(dirname "$publish_dir")" && zip -qr "$zip_path" "$(basename "$publish_dir")")
  fi

  notarize_archive "$zip_path"

  local size_bytes
  size_bytes="$(wc -c < "$zip_path" | tr -d ' ')"
  echo "Package: $zip_path ($size_bytes bytes)"

  rm -rf "$headless_dir"
  mkdir -p "$headless_dir"
  cp -R "$publish_dir/." "$headless_dir/"
  rm -rf "$headless_dir/desktop"
  rm -f "$headless_zip"
  if command -v ditto >/dev/null 2>&1; then
    ditto -c -k --keepParent "$headless_dir" "$headless_zip"
  else
    (cd "$(dirname "$headless_dir")" && zip -qr "$headless_zip" "$(basename "$headless_dir")")
  fi
  notarize_archive "$headless_zip"
  size_bytes="$(wc -c < "$headless_zip" | tr -d ' ')"
  echo "Package: $headless_zip ($size_bytes bytes)"
}

if [[ "$RID" == "all" ]]; then
  package_one "osx-arm64"
  package_one "osx-x64"
else
  package_one "$RID"
fi
