#!/usr/bin/env bash
set -euo pipefail
[[ $(uname -m) == arm64 ]] || { echo 'Expected an Apple Silicon runner' >&2; exit 1; }
work=$(mktemp -d)
chain="$work/signing.keychain-db"
cleanup() {
  security delete-keychain "$chain" 2>/dev/null || true
  rm -rf "$work"
}
trap cleanup EXIT
if [[ -n ${APPLE_CERT_P12_BASE64:-} ]]; then
  pass=$(openssl rand -hex 24)
  printf %s "$APPLE_CERT_P12_BASE64" | base64 --decode > "$work/cert.p12"
  security create-keychain -p "$pass" "$chain"
  security set-keychain-settings -lut 21600 "$chain"
  security unlock-keychain -p "$pass" "$chain"
  security list-keychains -d user -s "$chain" login.keychain-db
  security import "$work/cert.p12" -P "${APPLE_CERT_PASSWORD:-}" -A -t cert -f pkcs12 -k "$chain"
  security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$pass" "$chain"
  if [[ -z ${APPLE_SIGN_IDENTITY:-} ]]; then
    APPLE_SIGN_IDENTITY=$(security find-identity -v -p codesigning "$chain" | awk '/Developer ID Application/ {print $2; exit}')
    export APPLE_SIGN_IDENTITY
  fi
  [[ -n $APPLE_SIGN_IDENTITY ]] || { echo 'Developer ID Application identity missing' >&2; exit 1; }
fi
unset APPLE_CERT_P12_BASE64 APPLE_CERT_PASSWORD
bash tools/package-mac.sh --rid osx-arm64 --skip-frontend-build
for flavor in '' '-headless'; do
  root="$work/image$flavor"
  dmg="artifacts/OpenTwainPrint-osx-arm64$flavor.dmg"
  mkdir -p "$root"
  ditto "artifacts/osx-arm64$flavor/OpenTwainPrint" "$root/OpenTwainPrint"
  printf '%s\n' '#!/bin/bash' 'cd "$(dirname "$0")/OpenTwainPrint" || exit 1' \
    "exec /bin/bash ./install-autostart-mac.sh ${flavor:+--headless}" > "$root/Install.command"
  chmod +x "$root/Install.command"
  hdiutil create -ov -format UDZO -volname "OpenTwainPrint$flavor" -srcfolder "$root" "$dmg"
  if [[ -n ${APPLE_SIGN_IDENTITY:-} ]]; then
    codesign --timestamp --sign "$APPLE_SIGN_IDENTITY" "$dmg"
    if [[ -n ${APPLE_ID:-} && -n ${APPLE_TEAM_ID:-} && -n ${APPLE_APP_PASSWORD:-} ]]; then
      xcrun notarytool submit "$dmg" --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD" --wait
      xcrun stapler staple "$dmg"
    fi
  fi
  hdiutil verify "$dmg"
done
