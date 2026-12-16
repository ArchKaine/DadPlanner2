#!/usr/bin/env bash

set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
APPLICATIONS_DIR="$DATA_HOME/applications"
DESKTOP_FILE="$APPLICATIONS_DIR/dadplanner-2.desktop"
ICON_DIR="$DATA_HOME/icons/hicolor/512x512/apps"
ICON_FILE="$ICON_DIR/dadplanner-2.png"

quote_exec_arg() {
    local value="$1"
    value="${value//\\/\\\\}"
    value="${value//\"/\\\"}"
    value="${value//\`/\\\`}"
    value="${value//\$/\\\$}"
    printf '"%s"' "$value"
}

mkdir -p "$APPLICATIONS_DIR"

if [[ -x "$SCRIPT_DIR/DadPlanner2" ]]; then
    EXECUTABLE="$SCRIPT_DIR/DadPlanner2"
    EXEC_COMMAND="$(quote_exec_arg "$EXECUTABLE")"
    ICON_SOURCE="$SCRIPT_DIR/delta_icon.png"
else
    EXECUTABLE="$SCRIPT_DIR/dadplanner-2-run.sh"
    EXEC_COMMAND="/bin/bash $(quote_exec_arg "$EXECUTABLE")"
    ICON_SOURCE="$SCRIPT_DIR/Assets/delta_icon.png"
fi

if [[ ! -f "$ICON_SOURCE" ]]; then
    echo "Could not find the Dad Planner 2 application icon: $ICON_SOURCE" >&2
    exit 1
fi

mkdir -p "$ICON_DIR"
cp "$ICON_SOURCE" "$ICON_FILE"

cat > "$DESKTOP_FILE" <<EOF
[Desktop Entry]
Version=1.0
Type=Application
Name=Dad Planner 2
Comment=Offline personal event and recovery tracking
Exec=$EXEC_COMMAND
Icon=dadplanner-2
StartupWMClass=DadPlanner2
Terminal=false
Categories=Utility;Office;
StartupNotify=true
EOF

chmod 644 "$DESKTOP_FILE"

if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database "$APPLICATIONS_DIR" >/dev/null 2>&1 || true
fi

echo "Installed Dad Planner 2 in the application menu:"
echo "  $DESKTOP_FILE"
echo "The app icon will also be used for its taskbar entry. You can launch it with:"
echo "  gtk-launch dadplanner-2"
