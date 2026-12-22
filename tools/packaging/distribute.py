"""Package the ten desktop and CLI targets from a clean dotnet publish directory."""
from pathlib import Path
import argparse
import gzip
import hashlib
import io
import re
import shutil
import stat
import struct
import subprocess
import tarfile
import xml.etree.ElementTree as ET
import zipfile

from mac import ROOT, pack_icons, stage, verify_code

RIDS = ("win-x64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64")
VERSION = ET.parse(ROOT / "src/Directory.Build.props").findtext("./PropertyGroup/Version")
DESKTOP = """[Desktop Entry]
Type=Application
Name=Colony-NX
Comment=Build a personal Switch package from your copy of RimWorld
Comment[ru]=Собрать пакет для Switch из своей копии RimWorld
Exec=colony-nx-builder
Icon=io.github.lazzarov.colonynx
Terminal=false
Categories=Game;Utility;
StartupWMClass=Colony-NX-Installer
"""
INSTALL = r"""#!/bin/sh
set -eu
cd -- "$(dirname -- "$0")"
apps="${XDG_DATA_HOME:-"$HOME/.local/share"}/applications"
icons="${XDG_DATA_HOME:-"$HOME/.local/share"}/icons/hicolor/256x256/apps"
bin="$HOME/.local/bin"
mkdir -p "$bin" "$apps" "$icons"
install -m 755 Colony-NX "$bin/colony-nx-builder"
install -m 644 Colony-NX.png "$icons/io.github.lazzarov.colonynx.png"
exe="$(printf '%s' "$bin/colony-nx-builder" | sed 's/[\\"$`]/\\&/g; s/[%]/%%/g; s/\\/\\\\/g')"
while IFS= read -r line; do
    case "$line" in
      Exec=*) printf 'Exec="%s"\n' "$exe" ;;
      *) printf '%s\n' "$line" ;;
    esac
done < Colony-NX.desktop > "$apps/io.github.lazzarov.colonynx.desktop"
printf '%s\n' 'Colony-NX installed for this user.'
"""


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def archive(path, files):
    require(not path.exists(), f"Already exists: {path}")
    if path.suffix == ".zip":
        with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_DEFLATED) as z:
            for name, (payload, mode) in files.items():
                entry = zipfile.ZipInfo(name)
                entry.external_attr = (stat.S_IFREG | mode) << 16
                z.writestr(entry, payload, compress_type=zipfile.ZIP_DEFLATED)
        with zipfile.ZipFile(path, "r") as z:
            require(z.namelist() == list(files) and not z.testzip(), f"Invalid ZIP: {path}")
            for name in z.namelist():
                require(z.read(name) == files[name][0], f"ZIP mismatch: {name}")
        return
    with path.open("xb") as target, gzip.GzipFile(filename="", mode="wb", fileobj=target, mtime=0) as compressed:
        with tarfile.open(fileobj=compressed, mode="w", format=tarfile.USTAR_FORMAT) as tar:
            for name, (payload, mode) in files.items():
                item = tarfile.TarInfo(name)
                item.size = len(payload)
                item.mode = mode
                item.mtime = 1767225600
                tar.addfile(item, io.BytesIO(payload))
    with tarfile.open(path, "r:gz") as tar:
        require(tar.getnames() == list(files), "Unexpected archive entries")
        for item in tar.getmembers():
            payload, mode = files[item.name]
            require(item.isfile() and item.mode == mode and tar.extractfile(item).read() == payload,
                    f"Archive mismatch: {item.name}")


def verify_binary(path, rid):
    require(path.is_file() and not path.is_symlink() and 16 << 20 < path.stat().st_size < 200 << 20,
            f"Missing or incomplete executable: {path}")
    with path.open("rb") as stream:
        header = stream.read(1024)
    if rid.startswith("osx"):
        verify_code(path.read_bytes(), rid)
    elif rid == "win-x64":
        pe = struct.unpack_from("<I", header, 60)[0]
        require(header[:2] == b"MZ" and header[pe:pe + 6] == b"PE\0\0\x64\x86", "Expected Windows x64")
    else:
        cpu = {"linux-x64": 62, "linux-arm64": 183}[rid]
        require(header[:6] == b"\x7fELF\x02\x01" and struct.unpack_from("<H", header, 18)[0] == cpu,
                f"Expected {rid}")


def export(published, output, rid, signer):
    suffix = ".exe" if rid == "win-x64" else ""
    app = published / rid / "app" / ("Colony-NX-Installer" + suffix)
    cli = published / rid / "cli" / ("colony-nx" + suffix)
    for path in (app, cli):
        verify_binary(path, rid)
    target = output / "downloads"
    target.mkdir(parents=True, exist_ok=True)
    windows = rid == "win-x64"
    app_name = f"Colony-NX-{rid}"
    if windows:
        destination = target / "Colony-NX-Installer.exe"
        with app.open("rb") as source, destination.open("xb") as result:
            shutil.copyfileobj(source, result)
        require(digest(app) == digest(destination), "Windows executable mismatch")
    elif rid.startswith("osx"):
        stage(app, rid, VERSION, output / (app_name + ".tar"), signer)
    else:
        files = {
            "Colony-NX/Colony-NX": (app.read_bytes(), 0o755),
            "Colony-NX/Colony-NX.png": (pack_icons()[256], 0o644),
            "Colony-NX/Colony-NX.desktop": (DESKTOP.encode(), 0o644),
            "Colony-NX/install-desktop.sh": (INSTALL.encode(), 0o755),
        }
        archive(target / (app_name + ".tar.gz"), files)
    extension = ".zip" if windows else ".tar.gz"
    archive(target / ("Colony-NX-CLI-" + rid + extension), {cli.name: (cli.read_bytes(), 0o755)})


def build(dotnet, output, rid, signer):
    published = output / "publish"
    for kind, project in (("app", "src/Colony-NX.csproj"), ("cli", "src/Colony-NX.Cli/Colony-NX.Cli.csproj")):
        subprocess.run([dotnet, "publish", ROOT / project, "--configuration", "Release", "--no-restore",
                        "-r", rid, "--self-contained", "true", "-o", published / rid / kind], check=True)
    export(published, output, rid, signer)


def inventory(downloads):
    expected = {"Colony-NX-Installer.exe"}
    for rid in RIDS:
        extension = ".zip" if rid.startswith("win") else ".tar.gz"
        expected.add(f"Colony-NX-CLI-{rid}{extension}")
        if rid.startswith("osx"):
            expected.add(f"Colony-NX-{rid}.dmg")
        if rid.startswith("linux"):
            expected.add(f"Colony-NX-{rid}.tar.gz")
    require({p.name for p in downloads.iterdir() if p.name not in {"SHA256SUMS", "Colony-NX-updates.json"}} == expected,
            "Expected exactly five desktop and five CLI packages")
    lines = []
    for name in sorted(expected):
        path = downloads / name
        require(path.is_file() and not path.is_symlink() and 16 << 20 < path.stat().st_size < 200 << 20, name)
        lines.append(f"{digest(path)}  {name}\n")
    manifest = downloads / "Colony-NX-updates.json"
    if manifest.exists():
        require(manifest.is_file() and not manifest.is_symlink() and manifest.stat().st_size <= 32768, "Manifest size")
        lines.append(f"{digest(manifest)}  {manifest.name}\n")
    (downloads / "SHA256SUMS").write_text("".join(lines), encoding="utf-8", newline="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--signer", default="rcodesign")
    parser.add_argument("--rid", nargs="+", choices=RIDS, default=RIDS)
    parser.add_argument("--inventory", action="store_true")
    args = parser.parse_args()
    require(re.fullmatch(r"\d+\.\d+\.\d+(?:-beta\.\d+)?", VERSION or ""), "Unexpected version")
    if args.inventory:
        inventory(args.output / "downloads")
    else:
        for target in args.rid:
            build(args.dotnet, args.output.resolve(), target, args.signer)
