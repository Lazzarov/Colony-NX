"""Compare every extracted byte and all paths, independently of ZIP compression."""
import argparse
import hashlib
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
        if len(result) != 1669 or {name.split("/")[0] for name in result} != {"switch", "RimWorld.nsp"}:
            raise ValueError("Unexpected Core layout")
        return result


def compare(reference, candidate):
    old, new = inventory(reference), inventory(candidate)
    mismatches = [name for name in old.keys() | new.keys() if old.get(name) != new.get(name)]
    if mismatches:
        for name in sorted(mismatches)[:10]:
            print(name, old.get(name), new.get(name))
        raise ValueError(f"{len(mismatches)} changed files")
    print(f"Identical contents: {len(new)} files, {sum(size for size, _ in new.values()):,} bytes")
    for name in ("RimWorld.nsp", "switch/RimWorld-NX/RimWorld.nro"):
        print(name, new[name][1])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    compare(**vars(parser.parse_args()))
