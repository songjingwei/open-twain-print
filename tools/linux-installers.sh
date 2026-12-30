#!/usr/bin/env bash
set -euo pipefail
rid=${1:?Expected linux-x64 or linux-arm64}
case "$rid" in
  linux-x64) arch=amd64 ;;
  linux-arm64) arch=arm64 ;;
  *) exit 2 ;;
esac
version=${OTP_APP_VERSION:-0.0.0}
work=$(mktemp -d artifacts/nfpm.XXXXXXXX)
trap 'rm -rf "$work"' EXIT
printf '%s\n' '#!/bin/sh' 'cd /opt/opentwainprint || exit 1' 'exec ./OpenTwainPrint.Agent "$@"' > "$work/launcher"
for flavor in '' '-headless'; do
  src="artifacts/$rid$flavor/OpenTwainPrint"
  stem="artifacts/OpenTwainPrint-$rid$flavor"
  test -x "$src/OpenTwainPrint.Agent"
  tar -C "${src%/*}" -czf "$stem.tar.gz" OpenTwainPrint
  other=opentwainprint-headless
  if [[ -n $flavor ]]; then other=opentwainprint; fi
  cat > "$work/nfpm.yaml" <<EOF
name: opentwainprint$flavor
arch: $arch
platform: linux
version: "${version#v}"
maintainer: OpenTwainPrint contributors
description: OpenTwainPrint local Agent (Linux HTTP and mock devices)
license: Apache-2.0
conflicts: [$other]
contents:
  - src: $src
    dst: /opt/opentwainprint
    type: tree
  - src: $work/launcher
    dst: /usr/bin/opentwainprint
    file_info:
      mode: 0755
EOF
  for format in deb rpm; do
    nfpm package --config "$work/nfpm.yaml" --packager "$format" --target "$stem.$format"
  done
done
