"""Audit an exported Beta 4 bundle using only the Python standard library."""
from collections import Counter
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


BUNDLE = "63a3399558b07e3318d4a58a83876adb21409f6d78870f95885d6c825106c338"
FRAMEWORK = "78fe32c5f0771f861a0e52bad4955dab95924b4fc7bc70ee9c6add4aeed3b888"
BUILDS = json.loads((Path(__file__).resolve().parents[1] / "src/InstallerCore/GameBuilds.json").read_bytes())
ADAPTERS = {
    "1.7.5041.1065": "e7011392e025ed2bbf33faabf7afba46ae0c002bb009d3247dbce13b9a4287bb",
    "1.7.5021.1365": "8c437dba8c021640d2b2a2aa440ebf47b36ce39917f55dcfca8e960e4db736b6"
}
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
        allowed = {"home.bin", "nx-hbloader.txt"}
        require({b["AssemblyVersion"] for b in BUILDS} == ADAPTERS.keys(), "Unknown game profile")
        require(z.read("home.bin")[228064:228064+31427] == bytes(31427), "Nonempty HOME artwork")
        for build in BUILDS:
            version = build["AssemblyVersion"]
            prefix = version + "/"
            records = json.loads(z.read(prefix + "files.json"))
            counts = Counter(item["Kind"] for item in records)
            files = build["SourceFiles"]
            require(counts == {"copy": files - 7, "patch": 7, "runtime": 173}, "Unexpected file counts")
            require(len({x["Name"].casefold() for x in records}) == files + 173, "Duplicate file")
            require({x["Name"] for x in records if x["Kind"] == "patch"} == PATCHES, "Unexpected patches")
            entry, = (x for x in records if x["Name"] == "RimWorld.dll")
            require(entry["InputHash"] == build["AssemblySha256"], "Wrong Windows build")
            runtime = {x["Name"]: x["Hash"] for x in records if x["Kind"] == "runtime"}
            require(runtime.pop("Nx.Game.dll") == sha(z.read(prefix + "Nx.Game.dll")) == ADAPTERS[version],
                    "Platform adapter")
            allowed.update(prefix + name for name in ("port.bin", "files.json", "Nx.LaunchArt.dll", "Nx.Game.dll"))
            for name, expected in runtime.items():
                require("/" not in name and name.endswith(".dll"), "Runtime path")
                allowed.add("managed/" + name)
                require(sha(z.read("managed/" + name)) == expected, name)
            manifest = "".join(f"{runtime[n]}  {n}\n" for n in sorted(runtime)).encode()
            require(sha(manifest) == FRAMEWORK, "Framework identity")
            data = z.read(prefix + "port.bin")
            require(build["PortBuild"].encode() in data, "Wrong NRO")
            for start, size in [(build["SplashOffset"], build["SplashCapacity"]), (build["IconOffset"], 31427)]:
                require(data[start:start+size] == bytes(size), f"Nonempty artwork slot in {version}")
            print(f"{build['Version']} verified. The installer reads {files:,} game files locally.")
        require(len(allowed) == len(z.namelist()) == 174 + 4 * len(BUILDS) and allowed == set(z.namelist()), "Extra files")
        require(not z.testzip(), "CRC error")
        print("Verified shared runtime, adapters, converters, empty templates, notice and manifests.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    audit(parser.parse_args().bundle)
