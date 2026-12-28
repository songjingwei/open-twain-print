#!/usr/bin/env bash
set -euo pipefail

# Unloads the same user LaunchAgent used for GUI and --headless; neither mode is a system daemon.
LABEL="com.opentwainprint.agent"
PLIST_PATH="$HOME/Library/LaunchAgents/${LABEL}.plist"
INSTALL_DIR="$HOME/Applications/OpenTwainPrint"
REMOVE_FILES=0
REMOVE_DATA=0

usage() {
  cat <<'EOF'
Usage: uninstall-autostart-mac.sh [options]
  --install-dir <path>  Application directory (default: ~/Applications/OpenTwainPrint)
  --remove-files        Remove installed application files
  --remove-data         Remove historical data directory
  -h, --help            Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --install-dir) INSTALL_DIR="$2"; shift 2 ;;
    --remove-files) REMOVE_FILES=1; shift ;;
    --remove-data) REMOVE_DATA=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 1 ;;
  esac
done

UID_NUM="$(id -u)"
launchctl bootout "gui/${UID_NUM}/${LABEL}" 2>/dev/null || true

if [[ -f "$PLIST_PATH" ]]; then
  rm -f "$PLIST_PATH"
  echo "Removed LaunchAgent: $PLIST_PATH"
else
  echo "LaunchAgent not found (already removed)."
fi

pkill -f "OpenTwainPrint\.Agent" 2>/dev/null || true

if [[ "$REMOVE_FILES" -eq 1 && -d "$INSTALL_DIR" ]]; then
  echo "Removing application files: $INSTALL_DIR"
  rm -rf "$INSTALL_DIR"
fi

if [[ "$REMOVE_DATA" -eq 1 ]]; then
  DATA_DIR="${OTP_DATA_DIR:-$HOME/.local/share/OpenTwainPrint}"
  if [[ -d "$DATA_DIR" ]]; then
    echo "Removing data directory: $DATA_DIR"
    rm -rf "$DATA_DIR"
  fi
fi

echo "Uninstall complete."
