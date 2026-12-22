#!/bin/bash
set -euo pipefail

source "$(dirname "$0")/released-packages.sh"
arch=$1
case "$arch:$(uname -m)" in
    x64:x86_64|arm64:arm64) ;;
    *) echo "Unexpected architecture" >&2; exit 1 ;;
esac
work=$(cd "$(mktemp -d)" && pwd -P)
mount="$work/volume"
image="Colony-NX-osx-$arch.dmg"
cli="Colony-NX-CLI-osx-$arch.tar.gz"
app="$work/Colony-NX.app"
main="$app/Contents/MacOS/Colony-NX"
cd "$work"
mkdir "$mount" empty
verify_downloads "$image" "$cli"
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
codesign --verify --strict ./colony-nx
check_packages "$main" "osx-$arch"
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
