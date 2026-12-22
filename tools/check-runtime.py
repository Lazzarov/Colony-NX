"""Audit an exported Beta 3 bundle using only the Python standard library."""
from collections import Counter
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


BUNDLE = "17df1eaf2e67dfc1538ece300f0f9d723dedaa63773a71b4fd0d8d9e7ed9f712"
FRAMEWORK = "78fe32c5f0771f861a0e52bad4955dab95924b4fc7bc70ee9c6add4aeed3b888"
ADAPTER = "e680b626daab40c6d0f153c3c8d4a488056f160ffb8050d66a962673dc3c47ab"
PATCHES = {"Assembly-CSharp.dll", "RimWorld.dll", "Waylith.dll", "Waylith.Windowing.dll",
           "Brutal.Core.Common.dll", "Brutal.Vulkan.dll", "com.rlabrecque.steamworks.net.dll"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def audit(path):
    with path.open("rb") as f:
        require(hashlib.file_digest(f, "sha256").hexdigest() == BUNDLE, "Unexpected bundle SHA-256")
    with zipfile.ZipFile(path) as z:
        records = json.loads(z.read("files.json"))
        counts = Counter(item["Kind"] for item in records)
        require(counts == {"copy": 1486, "patch": 7, "runtime": 173}, "Unexpected file counts")
        require(len(set(x["Name"].casefold() for x in records)) == 1666, "Duplicate file")
        require({x["Name"] for x in records if x["Kind"] == "patch"} == PATCHES, "Unexpected patches")
        runtime = {x["Name"]: x["Hash"] for x in records if x["Kind"] == "runtime"}
        allowed = {"home.bin", "port.bin", "files.json", "Nx.LaunchArt.dll", "nx-hbloader.txt"}
        allowed.update("managed/" + name for name in runtime)
        require(len(allowed) == len(z.namelist()) == 178 and allowed == set(z.namelist()), "Extra files")
        for name, expected in runtime.items():
            require("/" not in name and name.endswith(".dll"), "Runtime path")
            require(sha(z.read("managed/" + name)) == expected, name)
        require(runtime.pop("Nx.Game.dll") == ADAPTER, "Platform adapter")
        manifest = "".join(f"{runtime[n]}  {n}\n" for n in sorted(runtime)).encode()
        require(sha(manifest) == FRAMEWORK, "Framework identity")
        for name, slots in {"port.bin": [(16742720, 293491), (28782648, 31427)],
                            "home.bin": [(228064, 31427)]}.items():
            data = z.read(name)
            for start, size in slots:
                require(data[start:start+size] == bytes(size), f"Nonempty artwork slot in {name}")
        require(not z.testzip(), "CRC error")
        print("Verified 172 runtime libraries, platform adapter, converter, two empty templates, notice and manifest.")
        print("The installer obtains 1,493 game files from the local installation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    audit(parser.parse_args().bundle)
