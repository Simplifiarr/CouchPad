#!/bin/bash
# Installs or updates the CouchPad Decky plugin from the latest GitHub release. In Desktop Mode, open
# Konsole and paste:
#
#   curl -fsSL https://raw.githubusercontent.com/Simplifiarr/CouchPad/main/deck/scripts/get.sh | bash
#
# or double-click CouchPad-Deck-Installer.desktop from the release. Asks for your sudo password once
# (Decky's plugin folder belongs to root). Your PIN and settings are kept.
set -euo pipefail

REPO="Simplifiarr/CouchPad"
PLUGINS="$HOME/homebrew/plugins"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

say()  { printf '\033[1;36m%s\033[0m\n' "$*"; }
fail() { printf '\033[1;31m%s\033[0m\n' "$*"; finish 1; }
finish() {
    # Opened by double-click: keep the window open so the result can be read.
    if [ -n "${COUCHPAD_PAUSE:-}" ] && [ -e /dev/tty ]; then
        printf '\nPress Enter to close.'; read -r _ </dev/tty || true
    fi
    exit "${1:-0}"
}

[ -d "$PLUGINS" ] || fail "Decky Loader isn't installed. Install it first from https://decky.xyz, then run this again."

if [ "$(passwd -S "${USER:-$(id -un)}" 2>/dev/null | awk '{print $2}')" = "NP" ]; then
    fail "Your Deck has no sudo password yet. Run 'passwd' in Konsole to set one, then run this again."
fi

say "Finding the latest CouchPad..."
URL="$(curl -fsSL -H 'User-Agent: CouchPad-installer' "https://api.github.com/repos/$REPO/releases/latest" | python3 -c '
import json, sys
r = json.load(sys.stdin)
print(next((a["browser_download_url"] for a in r.get("assets", []) if a["name"] == "CouchPad-Deck.zip"), ""))
')" || fail "Couldn't reach GitHub. Is the Deck online?"
[ -n "$URL" ] || fail "The latest release has no CouchPad-Deck.zip."

say "Downloading ${URL##*/download/}..."
curl -fsSL -o "$TMP/CouchPad.zip" "$URL" || fail "Download failed."
python3 -m zipfile -t "$TMP/CouchPad.zip" >/dev/null || fail "The download is damaged. Try again."

say "Installing (type your sudo password; nothing shows while you type)..."
# Unzip next to the old copy, then swap, so a failed unzip never leaves the plugin half-installed.
sudo bash -c '
set -e
rm -rf "$1/.couchpad-new"
mkdir -p "$1/.couchpad-new"
python3 -m zipfile -e "$2" "$1/.couchpad-new"
[ -f "$1/.couchpad-new/CouchPad/plugin.json" ] || { echo "Unexpected zip layout"; exit 1; }
rm -rf "$1/CouchPad"
mv "$1/.couchpad-new/CouchPad" "$1/CouchPad"
rm -rf "$1/.couchpad-new"
systemctl restart plugin_loader
' _ "$PLUGINS" "$TMP/CouchPad.zip" </dev/tty || fail "Install failed."

printf '\033[1;32m%s\033[0m\n' "CouchPad is installed. Decky is restarting; open CouchPad in the Decky menu (…) in a few seconds."
echo "If the Steam screen freezes after this, restart the Deck."
finish 0
