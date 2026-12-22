"""Assemble signed macOS application bundles and Finder installation media."""
import argparse
import hashlib
import io
import os
from pathlib import Path
import plistlib
import shutil
import stat
import struct
import subprocess
import tarfile
import tempfile

BUNDLE = "io.github.lazzarov.colonynx"
APP = "Colony-NX.app"
MAIN = APP + "/Contents/MacOS/Colony-NX"
ROOT = Path(__file__).resolve().parents[2]
BUNDLE_MARKER = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
ARCH = {"osx-arm64": 0x0100000C, "osx-x64": 0x01000007}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def pack_icons():
    data = (ROOT / "src/App.ico").read_bytes()
    count = struct.unpack_from("<H", data, 4)[0]
    images = {}
    for index in range(count):
        width, height, _, _, _, _, size, offset = struct.unpack_from("<4BHHII", data, 6 + 16 * index)
        image = data[offset:offset + size]
        check(width == height and image.startswith(b"\x89PNG\r\n\x1a\n"), "Unexpected ICO format")
        images[width or 256] = image
    return images


def icns():
    icons = pack_icons()
    sizes = {b"icp4": 16, b"icp5": 32, b"icp6": 64, b"ic07": 128, b"ic08": 256,
             b"ic11": 32, b"ic12": 64, b"ic13": 256}
    records = b"".join(struct.pack(">4sI", key, len(icons[n]) + 8) + icons[n] for key, n in sizes.items())
    return struct.pack(">4sI", b"icns", len(records) + 8) + records


def write_finder_view(path):
    from ds_store import DSStore
    with DSStore.open(str(path), "w+") as database:
        database["."]["vSrn"] = ("long", 1)
        database["."]["vstl"] = ("type", b"icnv")
        database["."]["bwsp"] = dict(ShowStatusBar=False, ShowTabView=False, ShowToolbar=False,
                                      ShowPathbar=False, ShowSidebar=False, ContainerShowSidebar=False,
                                      WindowBounds="{{240, 180}, {560, 288}}", SidebarWidth=0)
        database["."]["icvp"] = dict(viewOptionsVersion=1, backgroundType=0, gridOffsetX=0.0, gridOffsetY=0.0,
                                      gridSpacing=100.0, arrangeBy="none", showIconPreview=True,
                                      showItemInfo=False, labelOnBottom=True, textSize=14.0, iconSize=108.0,
                                      scrollPositionX=0.0, scrollPositionY=0.0)
        database[APP]["Iloc"] = (136, 126)
        database["Applications"]["Iloc"] = (424, 126)
    with DSStore.open(str(path), "r") as database:
        check(database[APP]["Iloc"] == (136, 126) and database["Applications"]["Iloc"] == (424, 126),
              "Finder positions missing")


def add_file(archive, name, data, mode=0o644):
    item = tarfile.TarInfo(name)
    item.mode, item.size, item.mtime = mode, len(data), 1767225600
    archive.addfile(item, io.BytesIO(data))


def stage(binary, rid, version, output, signer):
    check(not output.exists(), f"Destination exists: {output}")
    with tempfile.TemporaryDirectory(prefix="colony-bundle-") as work:
        root = Path(work)
        app = root / APP
        contents = app / "Contents"
        (contents / "MacOS").mkdir(parents=True)
        (contents / "Resources").mkdir()
        executable = root / MAIN
        shutil.copyfile(binary, executable)
        executable.chmod(0o755)
        info = dict(CFBundleName="Colony-NX", CFBundleDisplayName="Colony-NX", CFBundleExecutable="Colony-NX",
                    CFBundleIdentifier=BUNDLE, CFBundlePackageType="APPL", CFBundleDevelopmentRegion="en",
                    CFBundleShortVersionString=version.split("-")[0], CFBundleVersion=version.split("-")[0],
                    CFBundleIconFile="Colony-NX.icns", CFBundleInfoDictionaryVersion="6.0",
                    CFBundleAllowMixedLocalizations=True, LSMinimumSystemVersion="14.0",
                    NSHighResolutionCapable=True, NSPrincipalClass="NSApplication",
                    NSHumanReadableCopyright="Colony-NX • Lazar0v")
        (contents / "Info.plist").write_bytes(plistlib.dumps(info))
        (contents / "Resources/Colony-NX.icns").write_bytes(icns())
        original = binary.read_bytes()
        subprocess.run([signer, "sign", "--timestamp-url", "none", str(app)], check=True)
        verify_code(executable.read_bytes(), rid, original, contents)
        write_finder_view(root / ".DS_Store")
        with tarfile.open(output, "x", format=tarfile.USTAR_FORMAT) as archive:
            for path in sorted(app.rglob("*")):
                if path.is_file():
                    name = path.relative_to(root).as_posix()
                    add_file(archive, name, path.read_bytes(), 0o755 if name == MAIN else 0o644)
            add_file(archive, ".DS_Store", (root / ".DS_Store").read_bytes())
            alias = tarfile.TarInfo("Applications")
            alias.type, alias.mode, alias.linkname = tarfile.SYMTYPE, 0o777, "/Applications"
            archive.addfile(alias)
    print(f"{rid} app metadata, Finder layout and executable verified")


def signature(data):
    check(data[:4] == b"\xcf\xfa\xed\xfe", "Expected a thin Mach-O executable")
    pos = 32
    for _ in range(struct.unpack_from("<I", data, 16)[0]):
        command, length = struct.unpack_from("<II", data, pos)
        if command == 0x1D:
            start, size = struct.unpack_from("<II", data, pos + 8)
            check(start + size <= len(data), "Code signature extends beyond the file")
            return start, data[start:start + size]
        pos += length
    raise ValueError("Missing Mach-O code signature")


def verify_code(data, rid, original=None, contents=None):
    check(struct.unpack_from("<I", data, 4)[0] == ARCH[rid], "Unexpected CPU type")
    start, blob = signature(data)
    magic, size, count = struct.unpack_from(">3I", blob)
    check(magic == 0xFADE0CC0 and size <= len(blob), "Invalid Apple signature container")
    slots = dict(struct.unpack_from(">II", blob, 12 + i * 8) for i in range(count))
    offset = slots[0]
    magic, size, _, flags, hashes, ident, special, pages, limit = struct.unpack_from(">9I", blob, offset)
    directory = blob[offset:offset + size]
    check(magic == 0xFADE0C02 and flags & 2 and limit == start, "Expected ad-hoc signing")
    digest_len, algorithm, _, shift = struct.unpack_from(">4B", directory, 36)
    check(algorithm == 2 and digest_len == 32 and 12 <= shift <= 16, "Expected SHA-256 CodeDirectory")
    step = 1 << shift
    check(pages == (limit + step - 1) // step, "Missing signed pages")
    for p in range(pages):
        digest = hashlib.sha256(data[p * step:min(limit, (p + 1) * step)]).digest()
        check(digest == directory[hashes + p * 32:hashes + (p + 1) * 32], f"Mach-O page {p} changed")
    if contents:
        check(directory[ident:].split(b"\0", 1)[0].decode() == BUNDLE, "Wrong bundle identifier")
        for slot, path in [(1, "Info.plist"), (3, "_CodeSignature/CodeResources")]:
            raw = (contents / path).read_bytes()
            check(special >= slot and hashlib.sha256(raw).digest() ==
                  directory[hashes - slot * 32:hashes - (slot - 1) * 32], f"Unsigned {path}")
        resources = plistlib.loads((contents / "_CodeSignature/CodeResources").read_bytes())
        icon = "Resources/Colony-NX.icns"
        check(resources["files2"][icon]["hash2"] == hashlib.sha256((contents / icon).read_bytes()).digest(),
              "Incorrect signed icon")
    check(data.count(BUNDLE_MARKER) == 1, "No unique .NET bundle marker")
    marker = data.index(BUNDLE_MARKER)
    header = struct.unpack_from("<Q", data, marker - 8)[0]
    check(marker < header < start and struct.unpack_from("<I", data, header)[0] == 6, "Invalid single-file bundle")
    if original is not None:
        before, _ = signature(original)
        check(data[marker:before] == original[marker:before], "Signing changed the embedded application")


def check_volume(fstool, image, layout, fix=False):
    modes = {}
    for path in layout.rglob("*"):
        name = "/" + path.relative_to(layout).as_posix()
        modes[name] = "0777" if path.is_symlink() else "0755" if path.is_dir() or name == "/" + MAIN else "0644"
    commands = [f"chmod {mode} {name}" for name, mode in modes.items()] if fix else []
    commands.extend(f"info {name}" for name in modes)
    result = subprocess.run([fstool, "shell", image], input="\n".join(commands + ["quit", ""]),
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, check=True).stdout
    for name, mode in modes.items():
        section = result.split(f"path:   {name}\n", 1)
        check(len(section) == 2, f"Missing entry {name}")
        details = section[1].split("fstool:", 1)[0]
        check(f"mode:   {mode} " in details, f"Unexpected mode for {name}: {details}")
        if name == "/Applications":
            check("target: /Applications" in details, "Invalid destination")
        elif mode == "0644" or name == "/" + MAIN:
            data = subprocess.run([fstool, "cat", image, name], capture_output=True, check=True).stdout
            check(data == (layout / name[1:]).read_bytes(), f"Read-back failed for {name}")


def make_image(source, destination, fstool, fsck):
    check(os.name == "posix", "Use a Unix host to preserve the Applications symlink and permissions")
    check(not destination.exists(), f"Destination exists: {destination}")
    with tempfile.TemporaryDirectory(prefix="colony-dmg-") as work:
        base = Path(work)
        layout = base / "layout"
        layout.mkdir()
        allowed = {MAIN, APP + "/Contents/Resources/Colony-NX.icns", APP + "/Contents/Info.plist",
                   APP + "/Contents/_CodeSignature/CodeResources", ".DS_Store", "Applications"}
        with tarfile.open(source, "r:") as archive:
            check(len(archive.getmembers()) == len(allowed) and set(archive.getnames()) == allowed,
                  "Unexpected files in the application tar")
            for item in archive.getmembers():
                path = layout / item.name
                if item.name == "Applications":
                    check(item.issym() and item.linkname == "/Applications", "Invalid Applications link")
                    path.symlink_to("/Applications", target_is_directory=True)
                else:
                    check(item.isfile() and item.size < 256 << 20, "Unexpected application member")
                    path.parent.mkdir(parents=True, exist_ok=True)
                    with archive.extractfile(item) as src, path.open("xb") as dst:
                        shutil.copyfileobj(src, dst)
                    path.chmod(0o755 if item.name == MAIN else 0o644)
            check(stat.S_IMODE((layout / MAIN).stat().st_mode) == 0o755, "Missing execute bit")
        raw = base / "Colony-NX.hfs"
        image = base / "Colony-NX.dmg"
        size = (source.stat().st_size >> 20) + 24
        subprocess.run([fstool, "create", "-t", "hfsplus", "--label", "Colony-NX", "--size", f"{size}MiB",
                        "-o", raw, layout], check=True)
        check_volume(fstool, raw, layout, fix=True)
        subprocess.run([fsck, "-fn", raw], check=True)
        subprocess.run([fstool, "convert", raw, image], check=True)
        subprocess.run([fstool, "verify", image], check=True)
        check_volume(fstool, image, layout)
        with image.open("rb") as src, destination.open("xb") as dst:
            shutil.copyfileobj(src, dst)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    pack = sub.add_parser("stage")
    pack.add_argument("binary", type=Path)
    pack.add_argument("rid", choices=ARCH)
    pack.add_argument("version")
    pack.add_argument("output", type=Path)
    pack.add_argument("--signer", default="rcodesign")
    disk = sub.add_parser("image")
    disk.add_argument("source", type=Path)
    disk.add_argument("destination", type=Path)
    disk.add_argument("--fstool", default="fstool")
    disk.add_argument("--fsck", default="fsck.hfsplus")
    args = vars(parser.parse_args())
    command = args.pop("action")
    (stage if command == "stage" else make_image)(**args)
