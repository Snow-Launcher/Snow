# Every version tag builds a release; the tag sets Snow's version

Status: Accepted

## Context
`snow self-update` installs from the newest GitHub release, so each release must carry the files it
expects. Linux users on Mint, Ubuntu and Debian expect a `.deb` they can double-click to open in the
software installer.

## Decision
- Pushing a tag `v*` (e.g. `v0.2.0`) runs `.github/workflows/release.yml`: tests, then single-file builds of
  `Snow.Cli` for `linux-x64` and `win-x64` (`snow-linux-x64`, `snow-win-x64.exe`), a `.deb`
  (`snow-launcher_amd64.deb`, with a desktop entry and icon), and `SHA256SUMS`, published as a GitHub
  release with generated notes.
- `Directory.Build.props` sets `<Version>0.1.0</Version>` for local builds; a release build overrides it
  with the tag (`dotnet publish -p:Version=0.2.0`, the tag without its `v`).
- `LICENSE.txt` and `THIRD-PARTY-NOTICES.md` are release files too, and the `.deb` installs the notices next to its
  `copyright` file in `/usr/share/doc/snow-launcher/`: the licenses of the libraries inside the programs (ANGLE's
  BSD license among them) ask for their notices to go with the binaries.

## Consequences
- The version in `Directory.Build.props` is only the development default.
- File names in the release are a contract with `SelfUpdate.ParseRelease`.

## Where
- `.github/workflows/release.yml`
- `Directory.Build.props` (`Version`)
