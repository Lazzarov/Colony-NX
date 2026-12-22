#!/bin/bash
set -euo pipefail

source "$(dirname "$0")/released-packages.sh"
case "$(uname -m)" in
    x86_64) arch=x64 ;;
    aarch64) arch=arm64 ;;
    *) echo "Unexpected architecture" >&2; exit 1 ;;
esac
image="Colony-NX-linux-$arch.tar.gz"
cli="Colony-NX-CLI-linux-$arch.tar.gz"
work=$(mktemp -d)
cd "$work"
mkdir empty
verify_downloads "$image" "$cli"
tar -xzf "$image"
tar -xzf "$cli"
check_packages ./Colony-NX/Colony-NX "linux-$arch"
export XDG_CONFIG_HOME="$work/config"
export XDG_CACHE_HOME="$work/cache"
xvfb-run -a -s '-screen 0 1280x800x24' bash -ec '
    ./Colony-NX/Colony-NX --desktop > window.log 2>&1 &
    pid=$!
    for _ in {1..90}; do
        kill -0 "$pid" || { cat window.log; exit 1; }
        if xwininfo -root -tree | grep -F "\"Colony-NX\""; then
            kill "$pid"
            exit 0
        fi
        sleep 0.5
    done
    tail -30 window.log
    exit 1
'
