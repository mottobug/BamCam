#!/bin/bash
# Installs (or updates) BamCam on Linux from the latest release on GitHub.
#
#   curl -fsSL https://raw.githubusercontent.com/mottobug/BamCam/main/install-linux.sh | bash
#
# Options (after "bash -s --" when piped, e.g. "| bash -s -- --beta"):
#   --beta         the newest release, betas included
#   --version X    a given version, e.g. 0.9.6
#   --user         for the current user only, without root (the .tar.gz into ~/.local)
#   --package P    deb, rpm or tar instead of the one that fits the system
#
# Debian, Ubuntu, Mint, ...: the .deb with apt (which installs what it needs as well); Fedora, openSUSE, RHEL, ...:
# the .rpm with dnf, zypper or rpm; other systems and --user: the .tar.gz with its install.sh into ~/.local.
set -euo pipefail

repo="mottobug/BamCam"
beta=0
user=0
version=""
package=""
while [ $# -gt 0 ]; do
    case "$1" in
        --beta) beta=1 ;;
        --user) user=1 ;;
        --version) version="${2#v}"; shift ;;
        --package) package="$2"; shift ;;
        -h|--help) sed -n '2,13p' "$0" 2>/dev/null || true; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 1 ;;
    esac
    shift
done

if [ "$(uname -s)" != "Linux" ]; then
    echo "This script is for Linux. macOS: install-macos.sh; Windows: see https://github.com/$repo/releases" >&2
    exit 1
fi

case "$(uname -m)" in
    x86_64|amd64) rid="linux-x64" ;;
    aarch64|arm64) rid="linux-arm64" ;;
    *) echo "No BamCam package for this processor: $(uname -m)" >&2; exit 1 ;;
esac

# The kind of package: given, or the one the system installs itself.
if [ "$user" = 1 ]; then
    package="tar"
elif [ -z "$package" ]; then
    if command -v apt-get >/dev/null 2>&1 || command -v dpkg >/dev/null 2>&1; then package="deb"
    elif command -v dnf >/dev/null 2>&1 || command -v zypper >/dev/null 2>&1 || command -v rpm >/dev/null 2>&1; then package="rpm"
    else package="tar"
    fi
fi
case "$package" in
    deb) extension="deb" ;;
    rpm) extension="rpm" ;;
    tar) extension="tar.gz" ;;
    *) echo "Unknown package: $package (deb, rpm or tar)" >&2; exit 1 ;;
esac

# deb and rpm are installed system-wide: as root, or with sudo.
sudo=""
if [ "$package" != "tar" ] && [ "$(id -u)" != 0 ]; then
    if command -v sudo >/dev/null 2>&1; then sudo="sudo"
    else echo "Installing the .$extension needs root (or sudo). Without root: --user" >&2; exit 1
    fi
fi

# The release: a given version, the newest one (betas included) or the latest regular one.
if [ -n "$version" ]; then
    api="https://api.github.com/repos/$repo/releases/tags/v$version"
elif [ "$beta" = 1 ]; then
    api="https://api.github.com/repos/$repo/releases?per_page=10"
else
    api="https://api.github.com/repos/$repo/releases/latest"
fi
json=$(curl -fsSL "$api") || { echo "Could not ask GitHub for the releases ($api)." >&2; exit 1; }
pattern="-$rid\\.${extension//./\\.}"
url=$(printf '%s\n' "$json" | grep -o "\"browser_download_url\": *\"[^\"]*$pattern\"" | head -n 1 | sed 's/.*"\(https:[^"]*\)"$/\1/' || true)
if [ -z "$url" ]; then
    echo "No BamCam package .$extension for $rid found ($api)." >&2
    exit 1
fi

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
# Readable for apt's own download user, which would otherwise warn.
chmod 755 "$tmp"
file="$tmp/$(basename "$url")"
echo "Downloading $(basename "$url") ..."
curl -fL --progress-bar -o "$file" "$url"
chmod 644 "$file"

case "$package" in
    deb)
        if command -v apt-get >/dev/null 2>&1; then $sudo apt-get install -y "$file"
        else $sudo dpkg -i "$file"
        fi
        ;;
    rpm)
        if command -v dnf >/dev/null 2>&1; then $sudo dnf install -y "$file"
        elif command -v zypper >/dev/null 2>&1; then $sudo zypper --non-interactive install --allow-unsigned-rpm "$file"
        else $sudo rpm -Uvh --replacepkgs "$file"
        fi
        ;;
    tar)
        tar -xzf "$file" -C "$tmp"
        folder=$(find "$tmp" -mindepth 1 -maxdepth 1 -type d -name 'BamCam-*' | head -n 1)
        if [ -z "$folder" ] || [ ! -x "$folder/install.sh" ]; then
            echo "The package holds no install.sh." >&2
            exit 1
        fi
        "$folder/install.sh"
        case ":$PATH:" in
            *":$HOME/.local/bin:"*) ;;
            *) echo "Note: $HOME/.local/bin is not in PATH; start BamCam from the application menu or with $HOME/.local/bin/bamcam" ;;
        esac
        ;;
esac

echo "BamCam installed. Start it from the application menu or with: bamcam"
