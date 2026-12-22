"""Compare every extracted byte and all paths, independently of ZIP compression."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def inventory(path):
    with zipfile.ZipFile(path) as source:
        result = {}
        for file in source.infolist():
            name = file.filename
            if name in result or "\\" in name or any(part in ("", ".", "..") for part in name.split("/")):
                raise ValueError(f"Unsafe or duplicate path {name!r}")
            with source.open(file) as data:
                result[name] = file.file_size, hashlib.file_digest(data, "sha256").hexdigest()
        if len(result) not in {b["SourceFiles"] + 176 for b in BUILDS} or {name.split("/")[0] for name in result} != {"switch", "RimWorld.nsp"}:
            raise ValueError("Unexpected Core layout")
        return result


NRO = "switch/RimWorld-NX/RimWorld.nro"
BUILDS = json.loads((Path(__file__).resolve().parents[1] / "src/InstallerCore/GameBuilds.json").read_bytes())
STANDALONE = {
    "1.7.5041.1065": "f6954d826577ec1f95088df48051d99b83f3655d97d18c4ea67d7e1f49daf1f8",
    "1.7.5021.1365": "9ed80e4b3212c7bd30072771dcc54767390b4ea5815e7b002719a3a725648b9c"
}


def verify_splash(reference, candidate):
    with zipfile.ZipFile(reference) as archive:
        before = archive.read(NRO)
    with zipfile.ZipFile(candidate) as archive:
        after = archive.read(NRO)
    digest = hashlib.sha256(before).hexdigest()
    profile = next((b for b in BUILDS if STANDALONE[b["AssemblyVersion"]] == digest), None)
    if not profile:
        raise ValueError("The reference must contain a verified standalone Beta 4 NRO")
    start, length = profile["SplashOffset"], profile["SplashCapacity"]
    if before[:start] != after[:start] or before[start + length:] != after[start + length:]:
        raise ValueError("NRO changed outside the launch artwork slot")
    data = after[start:start + length]
    end = data.find(b"\xff\xd9") + 2
    if not data.startswith(b"\xff\xd8") or end < 4 or any(data[end:]):
        raise ValueError("Expected one launch JPEG followed by zero padding")
    cursor = 2
    while cursor < end - 4:
        marker, size = data[cursor:cursor + 2], int.from_bytes(data[cursor + 2:cursor + 4], "big")
        if marker == b"\xff\xc0" and data[cursor + 4:cursor + 10] == bytes.fromhex("080460050003"):
            print(f"Only the 1280x1120 launch JPEG changed ({end:,} bytes).")
            return
        if not marker.startswith(b"\xff") or size < 2 or marker == b"\xff\xda":
            break
        cursor += size + 2
    raise ValueError("Invalid launch JPEG dimensions")


def compare(reference, candidate, allow_standalone_splash=False):
    old, new = inventory(reference), inventory(candidate)
    mismatches = [name for name in old.keys() | new.keys() if old.get(name) != new.get(name)]
    if allow_standalone_splash and mismatches == [NRO]:
        verify_splash(reference, candidate)
        mismatches.clear()
        description = "Verified with new splash"
    else:
        description = "Identical contents"
    if mismatches:
        for name in sorted(mismatches)[:10]:
            print(name, old.get(name), new.get(name))
        raise ValueError(f"{len(mismatches)} changed files")
    print(f"{description}: {len(new)} files, {sum(size for size, _ in new.values()):,} bytes")
    for name in ("RimWorld.nsp", "switch/RimWorld-NX/RimWorld.nro"):
        print(name, new[name][1])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--allow-standalone-splash", action="store_true")
    compare(**vars(parser.parse_args()))
