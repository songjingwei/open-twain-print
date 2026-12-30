#!/bin/bash
set -euo pipefail
app=$1
work=$2
# Copy like Finder, then check that the embedded Agent can run independently.
ditto "$app" "$work/OpenTwainPrint.app"
resources="$work/OpenTwainPrint.app/Contents/Resources"
(cd src/desktop && OTP_TEST_MAC_RESOURCES="$resources" go test -count=1 -run '^TestInstalledMacAgent$' .)
ditto -x -k "$resources/agent.zip" "$work/bootstrap"
cd "$work/bootstrap/OpenTwainPrint"
test -x OpenTwainPrint.Agent
test -s wwwroot/index.html
test ! -e desktop
if [[ -n ${APPLE_SIGN_IDENTITY:-} ]]; then
  codesign --verify --strict ./OpenTwainPrint.Agent
  team=$(codesign -dv --verbose=4 ./OpenTwainPrint.Agent 2>&1 | sed -n 's/^TeamIdentifier=//p')
  [[ $team =~ ^[A-Z0-9]{10}$ ]]
  codesign --verify --deep --strict -R "=anchor apple generic and identifier \"com.songjingwei.opentwainprint.desktop\" and certificate leaf[subject.OU] = \"$team\"" "$app"
fi
export OTP_MANAGED_MAC=1 OTP_HEADLESS=1 OTP_MOCK=1 OTP_DATA_DIR="$work/test-data"
export Kestrel__Endpoints__Smoke__Url=http://127.0.0.1:0
./OpenTwainPrint.Agent > "$work/smoke.log" 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true; wait "$pid" || true' EXIT
for n in {1..90}; do
  url=$(sed -nE 's/.*Now listening on: (http:\/\/127\.0\.0\.1:[0-9]+).*/\1/p' "$work/smoke.log" | head -1)
  if [[ -n "$url" ]]; then
    curl --noproxy '*' -fsS "$url/api/v1/version" | grep -q '"flavor":"full"'
    curl --noproxy '*' -fsS "$url/" -o "$work/index.html"
    test -s "$work/index.html"
    echo 'Verified installed app resources and Agent HTTP startup.'
    exit 0
  fi
  kill -0 "$pid" 2>/dev/null || break
  sleep 0.5
done
tail -15 "$work/smoke.log"
exit 1
