#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
VERSION="${1:-$(python3 -c "import json; print(json.load(open('$SCRIPT_DIR/lore-version.json'))['loreVcsVersion'])")}"
BASE_URL="$(python3 -c "import json; print(json.load(open('$SCRIPT_DIR/lore-version.json'))['nugetBaseUrl'])")"
CACHE_DIR="$SCRIPT_DIR/.cache"
mkdir -p "$CACHE_DIR"

fetch_pkg() {
  local pkg_id="$1"
  local lower_id
  lower_id="$(echo "$pkg_id" | tr '[:upper:]' '[:lower:]')"
  local lower_ver
  lower_ver="$(echo "$VERSION" | tr '[:upper:]' '[:lower:]')"
  local out="$CACHE_DIR/${lower_id}.${lower_ver}.zip"
  local dir="$CACHE_DIR/${lower_id}.${lower_ver}"

  if [[ ! -f "$out" ]]; then
    echo "Downloading $pkg_id $VERSION..." >&2
    curl -fsSL "$BASE_URL/$lower_id/$lower_ver/${lower_id}.${lower_ver}.nupkg" -o "$out"
  fi
  rm -rf "$dir"
  unzip -q "$out" -d "$dir"
  echo "$dir"
}

WIN_DIR="$(fetch_pkg LoreVcs.runtime.win-x64)"
mkdir -p "$REPO_ROOT/Plugins/x86_64"
cp -f "$WIN_DIR"/runtimes/win-x64/native/* "$REPO_ROOT/Plugins/x86_64/"

LIN_DIR="$(fetch_pkg LoreVcs.runtime.linux-x64)"
mkdir -p "$REPO_ROOT/Plugins/Linux/x86_64"
cp -f "$LIN_DIR"/runtimes/linux-x64/native/* "$REPO_ROOT/Plugins/Linux/x86_64/"

MAC_DIR="$(fetch_pkg LoreVcs.runtime.osx-arm64)"
mkdir -p "$REPO_ROOT/Plugins/macOS/arm64"
cp -f "$MAC_DIR"/runtimes/osx-arm64/native/* "$REPO_ROOT/Plugins/macOS/arm64/"

echo "Done fetching LoreVcs native runtimes v$VERSION."
