#!/bin/sh
# Dropkeeper installer for Linux (x86_64). Installs for the current user only, no sudo.
#
#   curl -fsSL https://raw.githubusercontent.com/eduardopvieira/dropkeeper/main/install.sh | sh
#
# Options (after `sh -s --` when piped):
#   --version X.Y.Z   install that release instead of the latest
#   --autostart       also start Dropkeeper when you log in
#   --uninstall       remove Dropkeeper (asks nothing; your settings stay in ~/.config/dropkeeper)
#
# Running it again updates Dropkeeper. Every download is checked against the release's SHA256SUMS.txt.
set -eu

REPO="${DROPKEEPER_REPO:-eduardopvieira/dropkeeper}"
# Testing hook: a URL or file:// folder holding the release files, used instead of GitHub.
BASE_URL="${DROPKEEPER_BASE_URL:-}"

DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
CONFIG_HOME="${XDG_CONFIG_HOME:-$HOME/.config}"
APP_DIR="$DATA_HOME/dropkeeper"
BIN_DIR="$HOME/.local/bin"
BIN="$APP_DIR/dropkeeper"
LINK="$BIN_DIR/dropkeeper"
ICON="$DATA_HOME/icons/hicolor/256x256/apps/dropkeeper.png"
DESKTOP="$DATA_HOME/applications/dropkeeper.desktop"
AUTOSTART="$CONFIG_HOME/autostart/dropkeeper.desktop"

say() { printf '%s\n' "$*"; }
fail() { printf 'dropkeeper: %s\n' "$*" >&2; exit 1; }
has() { command -v "$1" >/dev/null 2>&1; }

version=""
autostart=0
action=install
while [ $# -gt 0 ]; do
    case "$1" in
        --version) [ $# -ge 2 ] || fail "--version needs a value, e.g. --version 0.1.0"; version="${2#v}"; shift 2 ;;
        --autostart) autostart=1; shift ;;
        --uninstall) action=uninstall; shift ;;
        -h|--help) sed -n '2,11p' "$0" 2>/dev/null || true; exit 0 ;;
        *) fail "unknown option: $1" ;;
    esac
done

refresh_menus() {
    if has update-desktop-database; then update-desktop-database -q "$DATA_HOME/applications" 2>/dev/null || true; fi
    if has gtk-update-icon-cache; then gtk-update-icon-cache -q -t "$DATA_HOME/icons/hicolor" 2>/dev/null || true; fi
}

if [ "$action" = uninstall ]; then
    rm -f "$LINK" "$DESKTOP" "$AUTOSTART" "$ICON"
    rm -rf "$APP_DIR"
    refresh_menus
    say "Dropkeeper removed."
    say "Your settings are still in $CONFIG_HOME/dropkeeper and the login in your keyring."
    say "To delete them: rm -rf \"$CONFIG_HOME/dropkeeper\" (log out in the app first to also revoke the login)."
    exit 0
fi

[ "$(uname -s)" = Linux ] || fail "this script is for Linux; on Windows, use the installer from the Releases page."
case "$(uname -m)" in
    x86_64|amd64) ;;
    *) fail "only x86_64 builds exist for now (this machine is $(uname -m))." ;;
esac

if has curl; then
    fetch() { curl -fsSL --retry 2 -o "$2" "$1"; }
elif has wget; then
    fetch() { wget -q -O "$2" "$1"; }
else
    fail "curl or wget is needed."
fi
has sha256sum || fail "sha256sum is needed (coreutils)."

if [ -z "$BASE_URL" ]; then
    if [ -z "$version" ]; then
        # github.com/<repo>/releases/latest redirects to .../releases/tag/vX.Y.Z; no API token needed.
        if has curl; then
            latest="$(curl -fsSLI -o /dev/null -w '%{url_effective}' "https://github.com/$REPO/releases/latest")" \
                || fail "could not reach GitHub."
        else
            latest="$(wget -q -S --spider "https://github.com/$REPO/releases/latest" 2>&1 \
                | sed -n 's/^ *[Ll]ocation: *//p' | tail -n 1 | tr -d '\r')"
        fi
        version="${latest##*/tag/v}"
        case "$version" in
            ''|*/*|*:*) fail "no release found at https://github.com/$REPO/releases." ;;
        esac
    fi
    BASE_URL="https://github.com/$REPO/releases/download/v$version"
elif [ -z "$version" ]; then
    fail "--version is needed with DROPKEEPER_BASE_URL."
fi

binary="Dropkeeper-$version-linux-x64"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT INT TERM

say "Downloading Dropkeeper $version..."
fetch "$BASE_URL/SHA256SUMS.txt" "$tmp/SHA256SUMS.txt" || fail "could not download SHA256SUMS.txt from $BASE_URL."
fetch "$BASE_URL/$binary" "$tmp/$binary" || fail "could not download $binary."
fetch "$BASE_URL/Dropkeeper-icon.png" "$tmp/Dropkeeper-icon.png" || fail "could not download the icon."

say "Checking SHA-256..."
for f in "$binary" Dropkeeper-icon.png; do
    line="$(grep "  $f\$" "$tmp/SHA256SUMS.txt" || true)"
    [ -n "$line" ] || fail "$f is missing from SHA256SUMS.txt."
    (cd "$tmp" && printf '%s\n' "$line" | sha256sum -c --quiet -) || fail "$f does not match SHA256SUMS.txt; nothing was installed."
done

mkdir -p "$APP_DIR" "$BIN_DIR" "$(dirname "$ICON")" "$(dirname "$DESKTOP")"
# Copy next to the target, then rename: a running Dropkeeper keeps its old file and is not disturbed.
cp "$tmp/$binary" "$BIN.new"
chmod 755 "$BIN.new"
mv -f "$BIN.new" "$BIN"
ln -sf "$BIN" "$LINK"
cp "$tmp/Dropkeeper-icon.png" "$ICON"

write_entry() {
    cat > "$1" <<EOF
[Desktop Entry]
Type=Application
Name=Dropkeeper
Comment=Farms Steam trading cards from the tray
Comment[pt_BR]=Coleta cartas colecionáveis da Steam pela bandeja
Exec="$BIN"
Icon=dropkeeper
Terminal=false
Categories=Game;Utility;
StartupNotify=false
EOF
}
write_entry "$DESKTOP"
if [ "$autostart" = 1 ]; then
    mkdir -p "$(dirname "$AUTOSTART")"
    write_entry "$AUTOSTART"
fi
refresh_menus

say "Dropkeeper $version installed: open it from your app menu, or run: dropkeeper"
if [ "$autostart" = 1 ]; then say "It will also start when you log in."; fi

case ":$PATH:" in
    *":$BIN_DIR:"*) ;;
    *) say "Note: $BIN_DIR is not in your PATH, so 'dropkeeper' will not run from a terminal until you add it." ;;
esac

if ! has secret-tool; then
    say ""
    say "Missing: secret-tool. Without it the login is not saved and the QR code is asked for every time."
    if has apt-get; then say "  Install it with: sudo apt install libsecret-tools"
    elif has dnf; then say "  Install it with: sudo dnf install libsecret"
    elif has pacman; then say "  Install it with: sudo pacman -S libsecret"
    elif has zypper; then say "  Install it with: sudo zypper install libsecret-tools"
    else say "  Install your distribution's libsecret tools package."
    fi
fi
case "${XDG_CURRENT_DESKTOP:-}" in
    *GNOME*)
        say ""
        say "GNOME: the tray icon needs the 'AppIndicator and KStatusNotifierItem Support' extension." ;;
esac
if pgrep -x dropkeeper >/dev/null 2>&1; then
    say ""
    say "Dropkeeper is running: choose Exit in its tray menu and open it again to use the new version."
fi
