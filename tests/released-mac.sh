#!/bin/bash
set -euo pipefail

version=0.20.25-beta.3
checksums=4b2ba15a98aa8c64e0946f3c00890befa18c2e91003249b98d90672f23dda022
arch=$1
case "$arch:$(uname -m)" in
    x64:x86_64|arm64:arm64) ;;
    *) echo "Unexpected architecture" >&2; exit 1 ;;
esac
repo=https://github.com/Lazzarov/Colony-NX
release="$repo/releases/download/v$version"
work=$(cd "$(mktemp -d)" && pwd -P)
mount="$work/volume"
image="Colony-NX-osx-$arch.dmg"
cli="Colony-NX-CLI-osx-$arch.tar.gz"
app="$work/Colony-NX.app"
main="$app/Contents/MacOS/Colony-NX"
cd "$work"
mkdir "$mount" empty
download() {
    curl --fail --location --silent --show-error --retry 3 --max-time 180 --proto '=https' --proto-redir '=https' "$release/$1" -o "$1"
}
download SHA256SUMS
echo "$checksums  SHA256SUMS" | shasum -a 256 -c -
for asset in "$image" "$cli"; do
    download "$asset"
    awk -v asset="$asset" '$2 == asset { print; found++ } END { exit found != 1 }' SHA256SUMS | shasum -a 256 -c -
done
hdiutil verify "$image"
hdiutil attach -nobrowse -readonly -mountpoint "$mount" "$image"
trap 'hdiutil detach "$mount"' EXIT
test -L "$mount/Applications"
test "$(readlink "$mount/Applications")" = /Applications
ditto "$mount/Colony-NX.app" "$app"
hdiutil detach "$mount"
trap - EXIT
plutil -lint "$app/Contents/Info.plist"
codesign --verify --deep --strict --verbose=2 "$app"
tar -xzf "$cli"
for binary in "$main" ./colony-nx; do
    test -x "$binary"
    codesign --verify --strict "$binary"
    "$binary" --version | grep -F "Colony-NX $version (osx-$arch)"
    if "$binary" --build "$PWD/empty" "$PWD/game.zip" > missing.log 2>&1; then
        echo 'Accepted an empty game folder' >&2
        exit 1
    fi
    grep -F 'RimWorld.exe' missing.log
    test ! -e game.zip
done
"$main" --export-runtime app.zip
./colony-nx --export-runtime cli.zip
cmp app.zip cli.zip
unzip -tq app.zip
"$main" --desktop > window.log 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true' EXIT
cat > window.swift <<'SWIFT'
import CoreGraphics
import Darwin
import Foundation

guard let pid = Int(CommandLine.arguments[1]) else { exit(2) }
for _ in 0..<90 {
    guard kill(Int32(pid), 0) == 0 else { exit(1) }
    let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                              kCGNullWindowID) as? [[String: Any]] ?? []
    for window in windows where window[kCGWindowOwnerPID as String] as? Int == pid {
        guard let bounds = window[kCGWindowBounds as String] as? [String: Any],
              let width = bounds["Width"] as? NSNumber, let height = bounds["Height"] as? NSNumber,
              width.intValue >= 700, height.intValue >= 400 else { continue }
        print("Colony-NX window is visible (\(width) × \(height))")
        exit(0)
    }
    Thread.sleep(forTimeInterval: 0.5)
}
exit(1)
SWIFT
swift window.swift "$pid" || { tail -30 window.log; exit 1; }
