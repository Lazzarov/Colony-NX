# Colony-NX Beta 4

If your Steam copy of RimWorld updated to **1.7.5041 rev1065**, you can now build a Switch ZIP from that installation. **1.7.5021 rev1365** still works. On macOS, select the Steam `RimWorld` folder or `RimWorld.app`.

- The builder detects the version in the selected folder and checks the files against that build. If the game changed since your last ZIP, it offers to rebuild.
- The Switch port groups file checks during startup and reuses recently read game data to reduce small reads from the microSD card.
- The HOME shortcut, saves, right-stick menu and 100–150% interface scale carry over from Beta 3.

## Updating

1. Download the [builder for your computer](https://github.com/Lazzarov/Colony-NX#downloads). On a Mac, drag Colony-NX from the DMG into Applications. The app is ad-hoc signed and has no Apple notarization.
2. Select your Steam game folder and create a fresh ZIP. On macOS, the builder reads the managed files inside `RimWorld.app/Contents/MacOS`.
3. Back up `/switch/RimWorld-NX/User/` and merge the new `switch` folder into your microSD root. Leave your saves in place. If you already have the HOME shortcut, you can keep it.

These downloads contain the builder only. Supply your own game files. Steam features, Workshop, mods and DLC remain disabled. Keep your personal ZIP private.

[Installation and controls](https://github.com/Lazzarov/Colony-NX#installation) · [Command line](https://github.com/Lazzarov/Colony-NX/blob/main/docs/BUILD.md#command-line) · [Report a problem](https://github.com/Lazzarov/Colony-NX/issues)
