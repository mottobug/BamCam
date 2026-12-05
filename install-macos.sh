#!/bin/bash
# Installs (or updates) BamCam on macOS from the latest release on GitHub.
#
#   curl -fsSL https://raw.githubusercontent.com/mottobug/BamCam/main/install-macos.sh | bash
#
# Options (after "bash -s --" when piped, e.g. "| bash -s -- --beta"):
#   --beta         the newest release, betas included
#   --user         into ~/Applications instead of /Applications
#   --version X    a given version, e.g. 0.9.5
#
# Why this way: BamCam has no Apple developer certificate. macOS checks an app with Gatekeeper and warns about it
# only when the app carries the "quarantine" flag, which browsers and mail put on what they download. curl does not,
# so BamCam installed by this script starts without the warning. The app itself is the same .zip as on the release
# page (ad-hoc signed, which Apple Silicon needs to run it).
set -euo pipefail

repo="mottobug/BamCam"
beta=0
user=0
version=""
while [ $# -gt 0 ]; do
    case "$1" in
        --beta) beta=1 ;;
        --user) user=1 ;;
        --version) version="${2#v}"; shift ;;
        -h|--help) sed -n '2,10p' "$0" 2>/dev/null || true; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 1 ;;
    esac
    shift
done

if [ "$(uname -s)" != "Darwin" ]; then
    echo "This script is for macOS. Linux: install-linux.sh; Windows: see https://github.com/$repo/releases" >&2
    exit 1
fi

case "$(uname -m)" in
    arm64) rid="osx-arm64" ;;
    x86_64) rid="osx-x64" ;;
    *) echo "Unknown processor: $(uname -m)" >&2; exit 1 ;;
esac

# The release: a given version, the newest one (betas included) or the latest regular one.
if [ -n "$version" ]; then
    api="https://api.github.com/repos/$repo/releases/tags/v$version"
elif [ "$beta" = 1 ]; then
    api="https://api.github.com/repos/$repo/releases?per_page=10"
else
    api="https://api.github.com/repos/$repo/releases/latest"
fi
json=$(curl -fsSL "$api") || { echo "Could not ask GitHub for the releases ($api)." >&2; exit 1; }
# BamCam's own package (BamCam-<version>-<rid>.zip), not a plugin ZIP of the same platform.
url=$(printf '%s\n' "$json" | grep -o "\"browser_download_url\": *\"[^\"]*/BamCam-[0-9][^\"/]*-$rid\.zip\"" | head -n 1 | sed 's/.*"\(https:[^"]*\)"$/\1/' || true)
if [ -z "$url" ]; then
    echo "No BamCam package for $rid found ($api)." >&2
    exit 1
fi

if [ "$user" = 1 ] || [ ! -w /Applications ]; then
    target="$HOME/Applications"
    mkdir -p "$target"
else
    target="/Applications"
fi

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
echo "Downloading $(basename "$url") ..."
curl -fL --progress-bar -o "$tmp/BamCam.zip" "$url"
# ditto keeps the bundle as it is (permissions, the signature).
ditto -x -k "$tmp/BamCam.zip" "$tmp/unpacked"
if [ ! -d "$tmp/unpacked/BamCam.app" ]; then
    echo "The package holds no BamCam.app." >&2
    exit 1
fi

if pgrep -xq BamCam; then
    echo "BamCam is running: please close it first, then run this again." >&2
    exit 1
fi
rm -rf "$target/BamCam.app"
mv "$tmp/unpacked/BamCam.app" "$target/BamCam.app"
# In case the package was downloaded with the flag before (does no harm otherwise).
xattr -dr com.apple.quarantine "$target/BamCam.app" 2>/dev/null || true

echo "BamCam installed in $target/BamCam.app"
echo "Start it from Launchpad or Finder, or with: open \"$target/BamCam.app\""
