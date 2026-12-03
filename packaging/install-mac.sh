#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
root="/Library/Application Support/ClaudeSplit"
app="/Applications/Claude Split.app"
label="dev.claudesplit.routing"
plist="/Library/LaunchDaemons/$label.plist"
profile="$HOME/Library/Application Support/ClaudeSplitDesktop/profile.json"
if [[ -e "$root" || -e "$app" || -e "$plist" ]]; then
    echo 'Claude Split уже установлен. Сначала удалите прежнюю установку.' >&2
    exit 1
fi
umask 077
mkdir -p "$(dirname "$profile")"
if [[ ! -e "$profile" ]]; then
    printf '%s' '{"Enabled":false,"Server":"socks5://127.0.0.1:10808","Apps":[],"Domains":["claude.ai","anthropic.com"]}' > "$profile"
fi
sudo install -d -m 755 "$root"
sudo install -d -m 700 "$root/private"
sudo ditto "Claude Split.app" "$app"
sudo chown -R root:wheel "$app"
sudo chmod -R go-w "$app"
sudo ditto "$app" "$root/Claude Split.app"
sudo install -m 755 sing-box "$root/sing-box"
printf '%s' "$profile" | sudo tee "$root/profile-path.txt" >/dev/null
sudo install -m 644 service.plist "$plist"
sudo launchctl bootstrap system "$plist"
mkdir -p "$HOME/Library/LaunchAgents"
agent="$HOME/Library/LaunchAgents/dev.claudesplit.tray.plist"
install -m 600 tray.plist "$agent"
launchctl bootstrap "gui/$(id -u)" "$agent"
echo "Claude Split доступен в строке меню."
