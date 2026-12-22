"""Exercise a self-contained GUI or CLI package in an isolated folder (Python 3.11+)."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile
import json

from compare_packages import BUILDS, compare


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def mac_steam_layout(source, root):
    """Build a local Steam-style .app view without duplicating game bytes."""
    payload = root / "RimWorld.app" / "Contents" / "MacOS"
    for item in source.rglob("*"):
        if not item.is_file():
            continue
        relative = item.relative_to(source)
        target = payload / ("RimWorld" if relative.as_posix() == "RimWorld.exe" else relative)
        target.parent.mkdir(parents=True, exist_ok=True)
        try:
            os.link(item, target)
        except OSError:
            shutil.copyfile(item, target)
    return root


def run(installer, game, reference, allow_standalone_splash):
    def invoke(*args, expected=0, contains=None):
        p = subprocess.run([installer, *args], capture_output=True, timeout=300)
        message = p.stderr.decode("utf-8", "replace")
        if p.returncode != expected or (contains and contains not in message):
            raise RuntimeError(f"{args[0]} returned {p.returncode}: {message}")
        return message

    with tempfile.TemporaryDirectory(prefix="Colony-NX ") as work:
        root = Path(work)
        bundle = root / "host.zip"
        invoke("--export-runtime", bundle)
        checks = Path(__file__).resolve().parents[1] / "tools/check-runtime.py"
        import sys
        subprocess.run([sys.executable, "-B", checks, bundle], check=True)
        invoke("--export-runtime", bundle, expected=1)
        invoke("--invalid", expected=2)
        with zipfile.ZipFile(bundle) as z:
            version = (game / "Version.txt").read_text(encoding="utf-8-sig").strip()
            profile, = (b for b in BUILDS if b["Version"] == version)
            directory = profile["AssemblyVersion"] + "/"
            files = [r for r in json.loads(z.read(directory + "files.json")) if r["Kind"] != "runtime"]
            if len(files) != profile["SourceFiles"]:
                raise RuntimeError("Incorrect game input count")

        def originals():
            paths = [game / r.get("Source", r["Name"]) for r in files]
            paths.append(game / "RimWorld.exe")
            return {p: digest(p) for p in paths}

        before = originals()
        test = root / "Копия игры"
        test.mkdir()
        target = root / "Моя колония.zip"
        invoke("--build", test, target, expected=1, contains="RimWorld.exe")
        shutil.copyfile(game / "RimWorld.exe", test / "RimWorld.exe")
        (test / "Version.txt").write_text("1.6", encoding="ascii")
        invoke("--build", test, target, expected=1, contains="supported RimWorld files")
        shutil.copyfile(game / "Version.txt", test / "Version.txt")
        invoke("--build", test, target, expected=1, contains="Missing game file")
        other = next(b for b in BUILDS if b["Version"] != version)
        (test / "Version.txt").write_text(other["Version"], encoding="ascii")
        invoke("--build", test, target, expected=1, contains="supported RimWorld files")
        shutil.copyfile(game / "Version.txt", test / "Version.txt")
        (test / "RimWorld.exe").write_bytes(b"other launcher")
        invoke("--build", test, target, expected=1, contains="supported RimWorld files")
        shutil.copyfile(game / "RimWorld.dll", test / "RimWorld.dll")
        invoke("--build", test, target, expected=1, contains="Missing game file")
        first = test / files[0].get("Source", files[0]["Name"])
        first.parent.mkdir(parents=True, exist_ok=True)
        first.write_bytes(b"corrupt")
        invoke("--build", test, target, expected=1, contains="differs")
        invoke("--build", game, root / "wrong.nsp", expected=1, contains="ZIP filename")
        invoke("--build", test, test / "inside.zip", expected=1, contains="outside")
        if target.exists() or any(root.glob("*.partial")):
            raise RuntimeError("Failure left a package behind")
        target.write_bytes(b"existing file")
        invoke("--build", game, target, expected=1, contains="already exists")
        if target.read_bytes() != b"existing file":
            raise RuntimeError("Existing file changed")
        print("Rejected invalid arguments, wrong version, missing and corrupt files, unsafe output and overwrite.")
        if reference:
            result = root / "Проверка сборки.zip"
            invoke("--build", game, result)
            compare(reference, result, allow_standalone_splash)
            native_root = mac_steam_layout(game, root / "Steam Mac")
            native_result = root / "Проверка Mac Steam.zip"
            invoke("probe", native_root)
            invoke("--build", native_root, native_result)
            compare(reference, native_result, allow_standalone_splash)
            print("Steam macOS bundle layout detected and produced the same ZIP.")
        if originals() != before or any(root.glob("*.partial")):
            raise RuntimeError("Game files changed or incomplete output remained")
        print("Original files unchanged. No partial ZIP left behind.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("installer", type=Path)
    parser.add_argument("game", type=Path)
    parser.add_argument("--reference", type=Path, help="Local known-good ZIP for a full build and comparison")
    parser.add_argument("--allow-standalone-splash", action="store_true")
    run(**vars(parser.parse_args()))
