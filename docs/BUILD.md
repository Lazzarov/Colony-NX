# Building the Windows installer

For a normal installation, [download the installer](https://github.com/Lazzarov/Colony-NX/releases/tag/v0.20.23-beta.1) and follow the [player guide](../README.md#installation). Only developers need the SDK.

## Build from a checkout

Beta 1 uses the .NET 10 SDK on Windows x64. The release was built with SDK 10.0.405. The Windows application is self-contained and includes its runtime.

This checkout contains the installer, its local patching code, the artwork converter and the [Switch platform sources](../port/). Building the installer reuses a pinned Switch runtime. The complete native toolchain, generated link inputs and ARM64 build are outside this checkout.

1. Download `Colony-NX-Installer.exe` from the [Beta 1 release](https://github.com/Lazzarov/Colony-NX/releases/tag/v0.20.23-beta.1). Verify its SHA-256 against the release notes.
2. Open PowerShell in a clean checkout. Export the runtime from the downloaded application. No game installation is needed for this step.

```powershell
$installer = (Resolve-Path .\Colony-NX-Installer.exe).Path
New-Item -ItemType Directory -Path runtime -Force | Out-Null
& $installer --export-runtime runtime/host.zip | Out-Host
if ($LASTEXITCODE) { throw 'Runtime export failed' }
(Get-FileHash runtime/host.zip).Hash
```

The expected SHA-256 of `host.zip` is `cde87613f834a939059cb02f86a3679c5cb7ba4538bcd33fa9f050e27cf6ee74`. The export refuses to replace an existing file.

3. Restore the locked packages and publish one EXE.

```powershell
dotnet restore src/Colony-NX.csproj -r win-x64 --locked-mode
dotnet publish src/Colony-NX.csproj -c Release -r win-x64 --no-restore -o out
```

## Contents of the package

- The runtime has 172 managed framework libraries, the Switch adapter, a texture conversion helper, two templates without game images, a loader notice and a manifest of paths, sizes and SHA-256 hashes.
- The installer verifies the Windows executable and 1,493 files in the exact supported game build. It copies 1,486 files and applies platform adaptations to temporary copies of seven assemblies. It reads no user saves or workshop content.
- The artwork helper reads the icon and loading screen from the local game. A different Windows font rasterizer can change the loading JPEG inside the NRO. The HOME shortcut still has to match its exact SHA-256.
- The installer reads all 1,669 output entries back and checks each digest before moving the ZIP into place. It never replaces an existing ZIP.

## Local verification

The optional checks use Python 3.11 or newer. The adapter check uses PowerShell 7.7 with Roslyn 5.9. Compiler versions can affect output hashes. Set `$game` to a licensed game folder and `$reference` to a previous personal ZIP from the same supported build.

```powershell
python tools/check-runtime.py runtime/host.zip
./tools/check-adapter.ps1 -GameRoot $game
python tests/installer.py out/Colony-NX-Installer.exe $game
python tests/installer.py out/Colony-NX-Installer.exe $game --reference $reference
```

The first installer check exercises error handling. The second also builds a new personal ZIP and compares its extracted contents against the reference. For a command-line build, use a fresh destination outside the game folder.

```powershell
& .\out\Colony-NX-Installer.exe --build $game .\out\personal.zip | Out-Host
if ($LASTEXITCODE) { throw 'Package creation failed' }
```

## Source map

| Location | Role |
| --- | --- |
| [src](../src/) | Windows UI, file selection, local verification and ZIP creation |
| [src/Patches](../src/Patches/) | Assembly adaptation and comparison of 90,656 method bodies |
| [src/Artwork](../src/Artwork/) | Local texture reader, compiled separately against the owner's Windows installation |
| [port/apps/game](../port/apps/game/) | Switch lifecycle, input, menus, save handling, audio and presentation |
| [port/platform](../port/platform/) | Controller, touch, rendering, storage and audio interfaces |
| [licenses](../licenses/) | Component attribution and license texts |

The platform adapter source order is listed in [managed.list](../port/managed.list). To compile the texture reader separately, run `dotnet build src/Artwork/Artwork.csproj -c Release "-p:GameRoot=$game"`. The checked runtime already contains the compiled reader.

The Switch host uses [CoreCLR](https://github.com/pixelomer/dotnet-runtime/tree/4a1e59e06fba330166a070eab784cc37a3232f6a), [Mesa NVK](https://github.com/danfromtico/mesa-switch/tree/4a04094393d9e0521cf30c377086e339767c3a0f), [libnx](https://github.com/switchbrew/libnx/tree/v4.12.0) and components adapted from [mtp-server-nx](https://github.com/retronx-team/mtp-server-nx/tree/2016ad0db0d419840df7ea025c1fae4aa83f55ff). The HOME shortcut uses nx-hbloader. The Windows installer uses [Mono.Cecil](https://github.com/jbevain/cecil/tree/0.11.6).

Keep game files, personal ZIPs and saves off GitHub, including in issues and pull requests.
