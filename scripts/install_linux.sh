#!/usr/bin/env bash
# Casualties: Together - Linux / Steam Deck installer
#
# Installs BepInEx + the latest Casualties: Together release into the
# Casualties: Unknown game folder (Steam + Proton).
#
# Usage:
#   ./install_linux.sh                     # auto-detect game, download latest mod
#   ./install_linux.sh --game-dir PATH     # use a specific game folder
#   ./install_linux.sh --mod-zip FILE.zip  # install from an already downloaded mod zip
#   ./install_linux.sh --uninstall         # remove the mod and BepInEx loader
#
# One-liner:
#   curl -fsSL https://raw.githubusercontent.com/creaturefeaturelarry/casualties-together/main/scripts/install_linux.sh | bash

set -euo pipefail

REPO="creaturefeaturelarry/casualties-together"
BEPINEX_URL="https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip"
FULLGAME_APPID="4576490"
DEMO_APPID="4576510"
LAUNCH_OPTION='WINEDLLOVERRIDES="winhttp=n,b" %command%'

GAME_DIR=""
MOD_ZIP=""
UNINSTALL=0

c_bold=$'\e[1m'; c_red=$'\e[31m'; c_green=$'\e[32m'; c_yellow=$'\e[33m'; c_reset=$'\e[0m'
if [[ ! -t 1 ]]; then c_bold=""; c_red=""; c_green=""; c_yellow=""; c_reset=""; fi

info() { printf '%s==>%s %s\n' "$c_green" "$c_reset" "$*"; }
warn() { printf '%swarning:%s %s\n' "$c_yellow" "$c_reset" "$*" >&2; }
die()  { printf '%serror:%s %s\n' "$c_red" "$c_reset" "$*" >&2; exit 1; }

usage() {
    cat <<'EOF'
Usage: install_linux.sh [options]
  --game-dir PATH     use a specific game folder instead of auto-detecting
  --mod-zip FILE.zip  install from an already downloaded mod zip
  --uninstall         remove the mod and the BepInEx loader
  -h, --help          show this help
EOF
    exit 0
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --game-dir)  GAME_DIR="${2:?--game-dir needs a path}"; shift 2 ;;
        --mod-zip)   MOD_ZIP="${2:?--mod-zip needs a file}"; shift 2 ;;
        --uninstall) UNINSTALL=1; shift ;;
        -h|--help)   usage ;;
        *) die "unknown option: $1 (see --help)" ;;
    esac
done

# ---------------------------------------------------------------- tools

download() { # url dest
    if command -v curl >/dev/null; then
        curl -fL --progress-bar -o "$2" "$1"
    elif command -v wget >/dev/null; then
        wget -q --show-progress -O "$2" "$1"
    else
        die "need curl or wget to download files"
    fi
}

fetch_text() { # url -> stdout
    if command -v curl >/dev/null; then curl -fsSL "$1"; else wget -qO- "$1"; fi
}

extract() { # zip destdir
    mkdir -p "$2"
    if command -v unzip >/dev/null; then
        unzip -qo "$1" -d "$2"
    elif command -v python3 >/dev/null; then
        python3 -I -m zipfile -e "$1" "$2"
    elif command -v bsdtar >/dev/null; then
        bsdtar -xf "$1" -C "$2"
    else
        die "need unzip, python3 or bsdtar to extract zip files"
    fi
}

# ---------------------------------------------------------------- locate game

steam_roots() {
    local candidates=(
        "$HOME/.steam/steam"
        "$HOME/.local/share/Steam"
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"   # Flatpak
        "$HOME/snap/steam/common/.local/share/Steam"                  # Snap
    )
    local seen=() c real s dup
    for c in "${candidates[@]}"; do
        [[ -d "$c/steamapps" ]] || continue
        real="$(readlink -f "$c")"
        dup=0
        for s in "${seen[@]+"${seen[@]}"}"; do [[ "$s" == "$real" ]] && dup=1; done
        (( dup )) && continue
        seen+=("$real")
        echo "$real"
    done
}

library_dirs() {
    local root vdf
    while IFS= read -r root; do
        echo "$root"
        vdf="$root/steamapps/libraryfolders.vdf"
        [[ -f "$vdf" ]] || continue
        # lines look like:   "path"		"/mnt/games/SteamLibrary"
        grep -E '^\s*"path"' "$vdf" | sed -E 's/^\s*"path"\s*"(.*)"\s*$/\1/' | sed 's/\\\\/\\/g'
    done < <(steam_roots) | awk '!seen[$0]++'
}

find_game_for_appid() { # appid -> prints game dir
    local lib manifest installdir
    while IFS= read -r lib; do
        manifest="$lib/steamapps/appmanifest_$1.acf"
        [[ -f "$manifest" ]] || continue
        installdir="$(grep -E '^\s*"installdir"' "$manifest" | sed -E 's/^\s*"installdir"\s*"(.*)"\s*$/\1/')"
        if [[ -n "$installdir" && -d "$lib/steamapps/common/$installdir" ]]; then
            echo "$lib/steamapps/common/$installdir"
            return 0
        fi
    done < <(library_dirs)
    return 1
}

if [[ -z "$GAME_DIR" ]]; then
    info "Looking for Casualties: Unknown in your Steam libraries..."
    if GAME_DIR="$(find_game_for_appid "$FULLGAME_APPID")"; then
        :
    elif GAME_DIR="$(find_game_for_appid "$DEMO_APPID")"; then
        warn "Only the demo was found. Current mod releases target the full game."
    else
        die "Could not find the game. Install it in Steam first, or pass --game-dir /path/to/CasualtiesUnknown"
    fi
fi

GAME_DIR="${GAME_DIR%/}"
[[ -f "$GAME_DIR/CasualtiesUnknown.exe" ]] ||
    die "'$GAME_DIR' does not look like the game folder (no CasualtiesUnknown.exe)"
info "Game folder: $c_bold$GAME_DIR$c_reset"

# ---------------------------------------------------------------- uninstall

if (( UNINSTALL )); then
    info "Removing Casualties: Together and the BepInEx loader..."
    rm -rf  "$GAME_DIR/BepInEx/plugins/Together"
    rm -f   "$GAME_DIR/BepInEx/patchers/CT_AutoUpdateApplier.dll" \
            "$GAME_DIR/BepInEx/patchers/autoupdater_patcher.dll" \
            "$GAME_DIR/winhttp.dll" \
            "$GAME_DIR/doorstop_config.ini" \
            "$GAME_DIR/.doorstop_version"
    info "Done. The BepInEx/ folder (configs, logs, other mods) was left in place."
    echo "    You can also remove the launch option: $LAUNCH_OPTION"
    exit 0
fi

# ---------------------------------------------------------------- install

if [[ -n "$MOD_ZIP" ]]; then
    [[ -f "$MOD_ZIP" ]] || die "mod zip not found: $MOD_ZIP"
    MOD_ZIP="$(readlink -f "$MOD_ZIP")"
fi

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

# Under Wine/Proton the process name is the exe name truncated to 15 chars.
if pgrep -x 'CasualtiesUnkno|CasualtiesUnknown.exe' >/dev/null 2>&1; then
    die "The game is running. Close it first."
fi

# BepInEx
info "Downloading BepInEx 5.4.23.5..."
download "$BEPINEX_URL" "$TMP/bepinex.zip"
info "Installing BepInEx..."
extract "$TMP/bepinex.zip" "$GAME_DIR"

# Mod
if [[ -z "$MOD_ZIP" ]]; then
    info "Finding the latest Casualties: Together release..."
    api="$(fetch_text "https://api.github.com/repos/$REPO/releases/latest")" ||
        die "could not reach the GitHub API. Download the mod zip yourself and pass --mod-zip FILE"
    urls="$(grep -oE '"browser_download_url"\s*:\s*"[^"]+\.zip"' <<<"$api" | sed -E 's/.*"(https[^"]+)"/\1/' || true)"
    url="$(grep -i fullgame <<<"$urls" | head -n1 || true)"
    [[ -n "$url" ]] || url="$(head -n1 <<<"$urls")"
    [[ -n "$url" ]] || die "no zip found in the latest release. Download it yourself and pass --mod-zip FILE"
    info "Downloading ${url##*/}..."
    MOD_ZIP="$TMP/mod.zip"
    download "$url" "$MOD_ZIP"
fi
info "Installing the mod..."
extract "$MOD_ZIP" "$TMP/mod"
[[ -d "$TMP/mod/mod/BepInEx" ]] || die "unexpected zip layout: no mod/BepInEx folder inside $MOD_ZIP"
cp -rf "$TMP/mod/mod/." "$GAME_DIR/"

[[ -f "$GAME_DIR/winhttp.dll" && -f "$GAME_DIR/BepInEx/plugins/Together/CasualtiesMP.dll" ]] ||
    die "install check failed: files are missing in $GAME_DIR"

# ---------------------------------------------------------------- done

cat <<EOF

${c_green}${c_bold}Installed!${c_reset}

${c_bold}One more step:${c_reset} Proton must be told to load BepInEx.
  1. In Steam, right-click ${c_bold}Casualties: Unknown${c_reset} > Properties > General
  2. Paste this into ${c_bold}Launch Options${c_reset}:

       ${c_bold}${LAUNCH_OPTION}${c_reset}

  3. Launch the game from Steam. Multiplayer buttons appear in the main menu.

If nothing shows up, check $GAME_DIR/BepInEx/LogOutput.log
(no LogOutput.log at all means the launch option is missing or mistyped).
EOF
