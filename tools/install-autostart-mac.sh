#!/usr/bin/env bash
set -euo pipefail

LABEL="com.opentwainprint.agent"
PLIST_PATH="$HOME/Library/LaunchAgents/${LABEL}.plist"
LOG_DIR="$HOME/Library/Logs/OpenTwainPrint"
INSTALL_DIR="$HOME/Applications/OpenTwainPrint"
SOURCE_DIR=""
IN_PLACE=0
NO_START=0
DATA_DIR=""
RETENTION_DAYS=""
HEADLESS=0

usage() {
  cat <<'EOF'
Usage: install-autostart-mac.sh [options]
  --source-dir <path>      Directory containing OpenTwainPrint.Agent
  --install-dir <path>     Target directory (default: ~/Applications/OpenTwainPrint)
  --in-place               Register LaunchAgent directly from source directory
  --no-start               Install and register LaunchAgent without starting immediately
  --data-dir <path>        Override OTP_DATA_DIR
  --retention-days <days>  Override OTP_RETENTION_DAYS (>= 0)
  --headless               Set OTP_HEADLESS=1 (GUI skipped). Still a user Login session LaunchAgent, not a daemon / Session 0.
  -h, --help               Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --source-dir) SOURCE_DIR="$2"; shift 2 ;;
    --install-dir) INSTALL_DIR="$2"; shift 2 ;;
    --in-place) IN_PLACE=1; shift ;;
    --no-start) NO_START=1; shift ;;
    --data-dir) DATA_DIR="$2"; shift 2 ;;
    --retention-days) RETENTION_DAYS="$2"; shift 2 ;;
    --headless) HEADLESS=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 1 ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Check hardware before touching an existing LaunchAgent, including under Rosetta.
if [[ "$(sysctl -n hw.optional.arm64 2>/dev/null || true)" != 1 ]]; then
  echo 'OpenTwainPrint requires Apple Silicon (arm64).' >&2
  exit 1
fi

if [[ -z "$SOURCE_DIR" ]]; then
  if [[ -f "$SCRIPT_DIR/OpenTwainPrint.Agent" ]]; then
    SOURCE_DIR="$SCRIPT_DIR"
  else
    CANDIDATE="$SCRIPT_DIR/../artifacts/osx-arm64/OpenTwainPrint"
    if [[ -f "$CANDIDATE/OpenTwainPrint.Agent" ]]; then
      SOURCE_DIR="$(cd "$CANDIDATE" && pwd)"
    else
      echo "Cannot locate OpenTwainPrint.Agent. Run from the extracted package directory or pass --source-dir." >&2
      exit 1
    fi
  fi
else
  SOURCE_DIR="$(cd "$SOURCE_DIR" && pwd)"
fi

if [[ -n "$RETENTION_DAYS" ]] && ! [[ "$RETENTION_DAYS" =~ ^[0-9]+$ ]]; then
  echo "retention-days must be a non-negative integer." >&2
  exit 1
fi

TARGET_DIR="$INSTALL_DIR"
if [[ "$IN_PLACE" -eq 1 ]]; then
  TARGET_DIR="$SOURCE_DIR"
fi

UID_NUM="$(id -u)"
launchctl bootout "gui/${UID_NUM}/${LABEL}" 2>/dev/null || true
pkill -f "OpenTwainPrint\.Agent" 2>/dev/null || true

if [[ "$TARGET_DIR" != "$SOURCE_DIR" ]]; then
  echo "Installing OpenTwainPrint to: $TARGET_DIR"
  mkdir -p "$TARGET_DIR"
  desktop="desktop/OpenTwainPrint.Desktop.app/Contents/MacOS/OpenTwainPrint.Desktop"
  if [[ "${OTP_AGENT_UPDATE:-0}" == 1 && -x "$SOURCE_DIR/$desktop" && -x "$TARGET_DIR/$desktop" ]]; then
    # Preserve the independently updated app. First installs and explicit flavor changes still replace it.
    for file in "$TARGET_DIR"/*; do
      [[ "${file##*/}" == desktop ]] || rm -rf "$file"
    done
    for file in "$SOURCE_DIR"/*; do
      [[ "${file##*/}" == desktop ]] || ditto "$file" "$TARGET_DIR/${file##*/}"
    done
  else
    rm -rf "$TARGET_DIR"/*
    ditto "$SOURCE_DIR" "$TARGET_DIR"
  fi
else
  echo "Registering OpenTwainPrint in place: $TARGET_DIR"
fi

BIN_PATH="$TARGET_DIR/OpenTwainPrint.Agent"
if [[ ! -f "$BIN_PATH" ]]; then
  echo "Missing executable after install: $BIN_PATH" >&2
  exit 1
fi
chmod +x "$BIN_PATH"

mkdir -p "$(dirname "$PLIST_PATH")" "$LOG_DIR"

ENV_BLOCK=""
if [[ -n "$DATA_DIR" || -n "$RETENTION_DAYS" || "$HEADLESS" -eq 1 ]]; then
  ENV_BLOCK="  <key>EnvironmentVariables</key>
  <dict>"
  if [[ -n "$DATA_DIR" ]]; then
    ENV_BLOCK="${ENV_BLOCK}
    <key>OTP_DATA_DIR</key>
    <string>${DATA_DIR}</string>"
  fi
  if [[ -n "$RETENTION_DAYS" ]]; then
    ENV_BLOCK="${ENV_BLOCK}
    <key>OTP_RETENTION_DAYS</key>
    <string>${RETENTION_DAYS}</string>"
  fi
  if [[ "$HEADLESS" -eq 1 ]]; then
    ENV_BLOCK="${ENV_BLOCK}
    <key>OTP_HEADLESS</key>
    <string>1</string>"
  fi
  ENV_BLOCK="${ENV_BLOCK}
  </dict>"
fi

cat > "$PLIST_PATH" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key>
  <string>${LABEL}</string>
  <key>ProgramArguments</key>
  <array>
    <string>${BIN_PATH}</string>
  </array>
  <key>WorkingDirectory</key>
  <string>${TARGET_DIR}</string>
  <key>RunAtLoad</key>
  <true/>
  <key>KeepAlive</key>
  <dict>
    <key>SuccessfulExit</key>
    <false/>
  </dict>
  <key>StandardOutPath</key>
  <string>${LOG_DIR}/agent.stdout.log</string>
  <key>StandardErrorPath</key>
  <string>${LOG_DIR}/agent.stderr.log</string>
${ENV_BLOCK}
</dict>
</plist>
EOF

echo "Registered LaunchAgent: $PLIST_PATH"

if [[ "$NO_START" -eq 0 ]]; then
  echo "Starting OpenTwainPrint.Agent..."
  launchctl bootstrap "gui/${UID_NUM}" "$PLIST_PATH"
  launchctl kickstart -k "gui/${UID_NUM}/${LABEL}"

  HEALTHY=0
  for _ in $(seq 1 20); do
    sleep 0.3
    if curl -fsS --max-time 2 "http://127.0.0.1:19876/api/v1/health" >/dev/null 2>&1; then
      HEALTHY=1
      break
    fi
  done

  if [[ "$HEALTHY" -eq 1 ]]; then
    echo "OpenTwainPrint.Agent is running at http://127.0.0.1:19876/"
  else
    echo "Warning: LaunchAgent loaded, but health check did not respond within 6s. Check $LOG_DIR/agent.stderr.log" >&2
  fi
fi
