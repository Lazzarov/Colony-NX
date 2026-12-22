# How update checks work

Colony-NX checks [GitHub Releases](https://github.com/Lazzarov/Colony-NX/releases) when you click **Check now** or opt into startup checks. The application sends no game paths, fingerprints or saves. A failed check leaves packaging available offline.

The stable channel skips prereleases and beta tags. The beta channel includes stable releases. Numeric components are compared in order, so beta 10 follows beta 9. A final version follows all beta releases with the same base version.

The app distinguishes the builder version, bundled Switch port and compatible Windows game version. Updating the desktop app never writes to the Switch. Use **Rebuild ZIP** to package a new port with your own files.

## Signed downloads

For a newer tag, the builder reads `Colony-NX-updates.json` from the corresponding GitHub release. Releases without that file can only be opened in the browser. The client never accepts arbitrary download paths from a manifest.

The signature covers UTF-8 lines with LF separators and no final newline. The first six lines are `Colony-NX/1`, channel, version without the leading v, port build ID, port version and game version. Each remaining line contains platform, package kind, fixed filename, decimal length and lowercase SHA-256, separated by one ASCII space. Sort these lines by platform and then kind using ordinal comparison. The signature is Base64 RSA-PSS with SHA-256. The public verification key ships in the application.

When you choose to download, the builder validates the signature, release tag, channel, platform, package kind and filename. It checks the byte limit while streaming and reads back the result. An interrupted or invalid download leaves earlier packages in place. The newest verified download can be reopened from **Updates**. Installation remains a separate action. The application never executes downloaded code during a check.

Downloads are kept in the `Updates` directory beside the [profile](BUILD.md#command-line). The files are independent of your ZIPs and saves. To verify a complete release offline, run `dotnet run -c Release --project tests/desktop/Colony-NX.Tests.csproj -- --verify-release /path/to/downloads` from the matching source version.
