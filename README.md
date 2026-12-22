<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="media/colony-nx-dark.svg">
    <img src="media/colony-nx-light.svg" alt="Colony-NX" width="360">
  </picture>
</p>

<p align="center">
  <strong>An unofficial port of RimWorld for Nintendo Switch</strong><br>
  Play on the console with a controller or the touchscreen. No PC connection needed after setup.
</p>

<p align="center">
  <a href="#downloads"><img src="media/download.svg" alt="Download Colony-NX" width="250"></a>
</p>

<p align="center">
  <a href="https://github.com/Lazzarov/Colony-NX/releases/tag/v0.20.26-beta.5">Beta 5 · 0.20.26</a> &nbsp;·&nbsp;
  <a href="#installation">Installation</a> &nbsp;·&nbsp;
  <a href="#controls">Controls</a> &nbsp;·&nbsp;
  <a href="docs/README.ru.md">Русский</a>
</p>

**Use your own Steam copy of RimWorld 1.7.5041 rev1065 or 1.7.5021 rev1365.** The builder runs on Windows, macOS and Linux. On macOS, select the Steam `RimWorld` folder or its `RimWorld.app` bundle. The downloads contain no game files or DLC.

[![Three colonists and their first potato field, captured on Nintendo Switch](media/colony.png)](media/colony.png)

<p align="center">
  <a href="media/menu.png"><img src="media/menu.png" alt="Main menu on Nintendo Switch" width="49%"></a>
  <a href="media/quick-access.png"><img src="media/quick-access.png" alt="Controller quick access menu" width="49%"></a><br>
  <sub>Captured on Nintendo Switch at 1280 × 720 during development.</sub>
</p>

## Downloads

| Platform | Desktop app | CLI |
| --- | --- | --- |
| Windows x64 | [EXE](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-Installer.exe) | [ZIP](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-win-x64.zip) |
| macOS · Apple Silicon | [DMG](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-osx-arm64.dmg) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-osx-arm64.tar.gz) |
| macOS · Intel | [DMG](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-osx-x64.dmg) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-osx-x64.tar.gz) |
| Linux x64 | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-linux-x64.tar.gz) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-linux-x64.tar.gz) |
| Linux ARM64 | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-linux-arm64.tar.gz) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-linux-arm64.tar.gz) |

On macOS, open the DMG and drag **Colony-NX** to **Applications**. The app is ad-hoc signed and has not been notarized by Apple, so macOS may require **Open Anyway** on the first launch. On Linux, extract the archive and run `Colony-NX`. Run `./install-desktop.sh` if you want an entry in your application menu.

[CLI commands](docs/BUILD.md#command-line) · [Checksums](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/SHA256SUMS)

## Installation

You'll need a homebrew-capable Switch, DBI for the HOME shortcut and about 1 GB free on your microSD card. If you're updating, back up `/switch/RimWorld-NX/User/` first.

1. Open the builder and select the Steam `RimWorld` folder. Colony-NX checks your Steam libraries and remembers the folder after a successful build. On macOS, the managed files are read from `RimWorld.app/Contents/MacOS` automatically.
2. Choose a new ZIP filename and click **Create ZIP**. After verification, click **Open folder**. Your game and existing ZIPs stay intact.
3. Extract the ZIP to the **root of your microSD card**. Merge the `switch` folder with the one already there. Keep the existing `User` folder.
4. In DBI, select `RimWorld.nsp` and press **X → Install**. Skip this step if the Colony-NX shortcut is already installed. Launch **RimWorld** from HOME. The first launch can take around two minutes.

New profiles start in English. Choose the language button on the main menu to switch to Russian or another included translation.

<details>
<summary><strong>What should be on the card?</strong></summary>

```text
microSD/
├── RimWorld.nsp
└── switch/
    └── RimWorld-NX/
        ├── RimWorld.nro
        ├── licenses/
        └── <build-id>/
```

The NSP adds a HOME shortcut. It launches `/switch/RimWorld-NX/RimWorld.nro`, so leave the generated data folder in place. You can also launch the NRO through hbmenu in **Application Mode**. Album's applet mode has too little memory.

</details>

## Controls

Press the **right stick** for quick access to colony tabs, remapping, sensitivity and the frame rate panel. Use **L / R** to switch tabs.

| Input | Action |
| --- | --- |
| Left stick | Pan the camera or scroll a list. Hold the stick down for a precise cursor. |
| Right stick | Move the cursor. Press to open quick access. |
| A / Y / B | Select or drag / give an order / go back |
| X / L + X | Architect or text input / draft selected colonists |
| L / R | Previous / next colonist |
| ZL / ZR | Zoom in / out, or scroll a list |
| D-pad | Up / down changes speed. Left / right rotates a building. |
| − / + | Pause / game menu |

<details>
<summary><strong>Group orders and touch gestures</strong></summary>

- Hold **L** and press **A** to add to your selection. Hold **L** and press **Y** to queue an order. Keep **L** held while choosing a context menu item.
- Tap to select, hold for actions, drag to draw a box, or swipe through lists. Drag with two fingers to move the map and pinch to zoom. Two-finger gestures still need more hardware testing.

</details>

## Beta 4

Beta 4 adds support for **RimWorld 1.7.5041 rev1065** and keeps **1.7.5021 rev1365**. If Steam updated your game, open the new builder and choose **Rebuild ZIP**. It checks the files and creates a separate archive. You can keep your previous ZIP.

The port reads fewer small chunks of game data from the microSD card. The HOME shortcut still points to the same NRO. Keep the generated folder named after your build ID alongside it.

Press **R3 → Display** to set the interface scale from **100% to 150%** in 10% steps. Choose **Apply**, then **Keep** within 10 seconds. Press **B** or let the timer run out to restore your previous scale. The main menu adjusts to fit the larger text.

The same panel has an FPS counter and a choice of 30 or 60 FPS. The default cap is 60. Performance depends on your map and colony. Beta 4 supports the base game only. DLC, Steam and Workshop are disabled.

<details>
<summary><strong>Saves, updates and troubleshooting</strong></summary>

- Back up `/switch/RimWorld-NX/User/` before updating. Saves are under `User/1.7/Saves/`.
- **Installer rejects a file** — check `Version.txt` for one of the two supported builds. Verify the original installation through your store and try again.
- **HOME immediately returns to the menu** — check the folder layout above. An extra directory around `switch/` breaks the shortcut.
- **First launch is slow** — give the game time to verify files and populate its cache. Installing the NSP alone is insufficient.

</details>

[Report a bug](https://github.com/Lazzarov/Colony-NX/issues/new) with your game version, console model and steps to reproduce it. Keep your personal ZIP, saves and game files private.

## Support development

[Support my open-source work on Lava.top](https://app.lava.top/lazar0v?tabId=donate)

- [One-time donation](https://app.lava.top/lazar0v?tabId=donate)
- [Supporter — $5/month](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/ba97919c-b43d-44ea-aee5-144ec3a8b4ef)
- [Builder — $10/month](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/6fd55da5-6818-418d-8a29-42f6df74c23f)
- [Maintainer — $25/month](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/9d84f39a-dee8-46c0-9149-fc775f4d5950)

Donations help cover hardware, testing and development time. They are voluntary and do not purchase private builds, game files, DLC, priority support or guaranteed features. Colony-NX and my other projects are independent and unofficial.

## Credits

Port by **Lazar0v**. Thanks to the teams behind [dotnet-switch](https://github.com/pixelomer/dotnet-switch), [Mesa for Switch](https://github.com/danfromtico/mesa-switch), [libnx](https://github.com/switchbrew/libnx), [sphaira](https://github.com/ITotalJustice/sphaira) and [nx-hbloader](https://github.com/switchbrew/nx-hbloader).

[Build the installer](docs/BUILD.md) · [Component licenses](licenses/) · [RimWorld EULA](https://rimworldgame.com/eula/)

<sub>Portions of the materials used to create this content/mod are trademarks and/or copyrighted works of Ludeon Studios Inc. All rights reserved by Ludeon. This content/mod is not official and is not endorsed by Ludeon.</sub>
