set -euo pipefail

version=0.20.26-beta.4
checksums=0c521b9bc3ec43c3461a386325fc01f523fcd6a4bf5ef66bc0a4d8e94be370e5
repo=https://github.com/Lazzarov/Colony-NX
release="$repo/releases/download/v$version"
download() {
    curl --fail --location --silent --show-error --retry 3 --max-time 180 --proto '=https' --proto-redir '=https' "$release/$1" -o "$1"
}
verify_downloads() {
    download SHA256SUMS
    echo "$checksums  SHA256SUMS" | shasum -a 256 -c -
    for asset in "$@"; do
        download "$asset"
        awk -v asset="$asset" '$2 == asset { print; found++ } END { exit found != 1 }' SHA256SUMS | shasum -a 256 -c -
    done
}

check_packages() {
    local main=$1 platform=$2
    for binary in "$main" ./colony-nx; do
        test -x "$binary"
        "$binary" --version | grep -F "Colony-NX $version ($platform)"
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
    echo "63a3399558b07e3318d4a58a83876adb21409f6d78870f95885d6c825106c338  app.zip" | shasum -a 256 -c -
    unzip -tq app.zip
}
