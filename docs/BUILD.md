# Building Colony-NX

For a personal Switch ZIP, choose a [desktop application or CLI](../README.md#downloads). The downloadable packages include .NET. Building from source needs the .NET 10 SDK and the port runtime below.

## Command line

Extract the CLI archive for your system. Run the following in a terminal, replacing the example paths with your own. Use `.\colony-nx.exe` in PowerShell.

```sh
./colony-nx --version
./colony-nx locate
./colony-nx check "/path/to/RimWorld"
./colony-nx build "/path/to/RimWorld" "/path/to/Colony-NX.zip"
./colony-nx profile
./colony-nx rebuild
```

- `probe <folder>` reads the version and hashes the launcher and game assembly. `check` verifies all 1,474 inputs for 1.7.5041 rev1065 or 1,493 for 1.7.5021 rev1365. On macOS, pass the Steam `RimWorld` folder or its `RimWorld.app` bundle. The managed files are resolved from `Contents/MacOS`.
- `build` saves the paths and version after verifying the output ZIP. `rebuild` uses that folder and chooses a new filename next to the previous ZIP. You can append a separate profile JSON path to `build`, `rebuild`, `profile` or `check`.
- `--build <folder> <new.zip>` creates the ZIP without reading or writing preferences. Progress goes to standard error. Press Ctrl+C to cancel.
- `updates beta` checks for new versions. `updates stable` ignores beta tags. Append `--download` to save a verified package. `updates cached` looks for the newest valid CLI package already downloaded.
- Exit codes are 0 for success, 1 for a file or processing error, 2 for invalid arguments, 3 for an incompatible build during `check`, and 130 for cancellation or timeout.

Profiles are in `%LOCALAPPDATA%\Colony-NX` on Windows, `~/Library/Application Support/Colony-NX` on macOS and `$XDG_CONFIG_HOME/Colony-NX` (normally `~/.config/Colony-NX`) on Linux. Delete `profile.json` to forget your settings. This leaves your game, ZIPs and saves in place.

## Rebuild from source

The checkout contains the builder, local adaptation code, artwork converter and [Switch platform sources](../port/). The native Switch host is reused from a verified runtime. The ARM64 toolchain and generated native link inputs are separate.

1. Export `runtime/host-b4.zip` from the [Beta 4 Windows installer](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.4/Colony-NX-Installer.exe) or any compatible Beta 4 CLI. There is no need to point this step at a game. On Windows, verify the Beta 4 executable before running it.

```powershell
$installer = (Resolve-Path .\Colony-NX-Installer.exe).Path
if ((Get-FileHash $installer).Hash -ne '22f3ce86b02bff5e9f65047aab3c449f9be59c23af866c4fa7f3c2ffde1ae441') { throw 'Unexpected installer' }
New-Item -ItemType Directory -Path runtime -Force | Out-Null
& $installer --export-runtime runtime/host-b4.zip | Out-Host
if ($LASTEXITCODE) { throw 'Runtime export failed' }
```

On Linux and macOS, use `mkdir -p runtime` and `./colony-nx --export-runtime runtime/host-b4.zip`. The output must be a new file. Its SHA-256 is `63a3399558b07e3318d4a58a83876adb21409f6d78870f95885d6c825106c338`.

2. Restore the locked dependencies and publish the target. The build used SDK 10.0.405. Replace `linux-x64` with `linux-arm64`, `osx-arm64`, `osx-x64` or `win-x64` as needed.

```sh
python tools/check-runtime.py runtime/host-b4.zip
dotnet restore src/Colony-NX.csproj --locked-mode
dotnet restore src/Colony-NX.Cli/Colony-NX.Cli.csproj --locked-mode
dotnet publish src/Colony-NX.csproj -c Release -r linux-x64 --self-contained true --no-restore -o out/app
dotnet publish src/Colony-NX.Cli/Colony-NX.Cli.csproj -c Release -r linux-x64 --self-contained true --no-restore -o out/cli
```

3. Run the checks with Python 3.11+ and the .NET SDK. The first command exercises the UI without a physical display. The optional second command needs your own game and a new output directory. Never share that directory because it contains a personal ZIP and local paths.

```sh
dotnet run -c Release --project tests/desktop/Colony-NX.Tests.csproj -- out/ui
dotnet run -c Release --project tests/desktop/Colony-NX.Tests.csproj -- out/local-ui "/path/to/RimWorld" --build
python tests/installer.py out/cli/colony-nx "/path/to/RimWorld"
python tests/compare_packages.py first.zip second.zip
```

The optional flag `--allow-standalone-splash` accepts a pinned standalone Beta 4 NRO for either game build. It checks every byte outside that build’s JPEG slot and verifies the new image dimensions and padding. Ordinary comparisons require all contents to match.

The two [build profiles](../src/InstallerCore/GameBuilds.json) share 172 framework libraries and a HOME template. Each profile supplies an adapter, an artwork reader and an empty NRO template. The builder copies 1,467 or 1,486 files and adapts temporary copies of seven assemblies. A different storefront launcher is accepted when the original game assembly and all required files match. The launcher is never run or copied into the package. It verifies all generated entries before moving the ZIP into place. It reads no user saves or Workshop content. The [label generator](../tools/LaunchLabels/) uses Inter to prepare the fixed boot messages. Game artwork comes from the owner's files during packaging.

## Distribution formats

`python tools/packaging/distribute.py out/dist --rid win-x64 linux-x64 linux-arm64` creates the desktop and CLI packages in `out/dist/downloads`. For macOS, install the pinned Python dependencies in a virtual environment with `python -m pip install --require-hashes -r tools/packaging/requirements-mac.txt`. Add [rcodesign](https://github.com/indygreg/apple-platform-rs/releases) 0.29.0 to PATH, then run the same distribution command with `--rid osx-arm64 osx-x64`.

For each Mac target, finish the disk image on Linux with [fstool](https://github.com/KarpelesLab/fstool) 0.6.1 and `fsck.hfsplus`. Use the same architecture in both filenames.

```sh
python tools/packaging/mac.py image out/dist/Colony-NX-osx-arm64.tar out/dist/downloads/Colony-NX-osx-arm64.dmg
python tools/packaging/mac.py image out/dist/Colony-NX-osx-x64.tar out/dist/downloads/Colony-NX-osx-x64.dmg
python tools/packaging/distribute.py out/dist --inventory
```

The disk-image builder checks the HFS+ tree, readback, file modes, the Applications link and UDIF checksums. The bundles use ad-hoc signing. A Mac is still required to verify Finder, Gatekeeper and the application itself. [Update verification](UPDATE_MANIFEST.md) is separate from Apple signing.

The **Check desktop packages** workflow has two manual options. Use `source` for the locked Windows build or `release` to open the published downloads on Intel and Apple Silicon Macs and on x64 and ARM64 Linux. The release checks verify the archive hashes, compare the CLI and app runtimes, reject an empty game folder and detect a visible window. They run without game files. A complete Switch ZIP still needs your own supported Steam installation of RimWorld.

## Source map

| Location | Role |
| --- | --- |
| [src](../src/) | Avalonia desktop app and build settings |
| [src/InstallerCore](../src/InstallerCore/) | File checks, local package creation, profiles and signed updates |
| [src/Colony-NX.Cli](../src/Colony-NX.Cli/) | Command-line entry point |
| [src/Patches](../src/Patches/) | Checks 90,692 method bodies for 1.7.5041 and 90,656 for 1.7.5021 |
| [src/Artwork](../src/Artwork/) | Local texture reader, compiled separately against the owner's game installation |
| [port/apps/game](../port/apps/game/) | Switch lifecycle, input, menus, save handling, audio and presentation |
| [port/platform](../port/platform/) | Controller, touch, rendering, storage and audio interfaces |
| [licenses](../licenses/) | Component attribution and license texts |

The platform adapter source order is listed in [managed.list](../port/managed.list). To compile the texture reader separately, run `dotnet build src/Artwork/Artwork.csproj -c Release "-p:GameRoot=$game"`. The checked runtime already contains the compiled reader.

The Switch host uses [CoreCLR](https://github.com/pixelomer/dotnet-runtime/tree/4a1e59e06fba330166a070eab784cc37a3232f6a), [Mesa NVK](https://github.com/danfromtico/mesa-switch/tree/4a04094393d9e0521cf30c377086e339767c3a0f), [libnx](https://github.com/switchbrew/libnx/tree/v4.12.0) and components adapted from [mtp-server-nx](https://github.com/retronx-team/mtp-server-nx/tree/2016ad0db0d419840df7ea025c1fae4aa83f55ff). The HOME shortcut uses nx-hbloader. The builder uses [Mono.Cecil](https://github.com/jbevain/cecil/tree/0.11.6).

Keep game files, personal ZIPs and saves off GitHub, including in issues and pull requests.
