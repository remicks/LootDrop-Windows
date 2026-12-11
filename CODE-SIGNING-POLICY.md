# Code signing policy

**Status: programs are not code-signed; update checksums are signed.**

LootDrop's programs don't carry a Windows code signing certificate, so Windows may show "Unknown publisher" or a SmartScreen warning. A certificate costs money every year, and the free SignPath Foundation program isn't available to this project, so there are no plans to code-sign for now.

## Signed update checksums

- Every release publishes `LootDrop-v2-<version>-SHA256SUMS.txt`, the SHA-256 of each release file, and `LootDrop-v2-<version>-SHA256SUMS.txt.sig`, an ECDSA P-256 signature of that list.
- The private signing key is kept offline on the maintainer's PC, encrypted for the maintainer's Windows account. It is never uploaded to GitHub, its secrets or its workflows.
- The signed text names this repository (`remicks/LootDrop-Windows`) and the release tag, so a signature can't be reused for another release.
- Install update and Download package check the signature with the public key built into the app (`Services/UpdateSignature.cs`) before downloading anything, then check the download against the signed list and GitHub's checksum. A release with a missing or wrong signature is never downloaded or installed from inside LootDrop.
- So someone who took over the GitHub account could publish files, but couldn't get them installed through LootDrop's updater.

## Checking a download yourself

1. Download the file and `LootDrop-v2-<version>-SHA256SUMS.txt` from the same release.
2. In PowerShell, run `Get-FileHash .\<file>` and compare the hash with the file's line in the checksum list.

## How releases are built

- The source is public, licensed under [GPL-3.0](LICENSE).
- Tester releases are built on the maintainer's PC with `Build-Tester-Releases.ps1`. The script stops if the dependency vulnerability audit fails, builds into a fresh folder and records SHA-256 checksums.
- The files are uploaded to a draft GitHub release. The maintainer then runs [Sign-Release.ps1](Sign-Release.ps1), which checks that the draft's tag points at the current `main` commit and that every file matches the checksum list. It signs the list, uploads the signature, publishes the release (a tester prerelease stays a prerelease) and checks the public signature again. Publishing starts the Discord announcement, which waits until every file, including the signature, is there.
- Third-party files (Avalonia, SkiaSharp and the .NET runtime) keep their publishers' own signatures.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [remicks](https://github.com/remicks) |
| Approvers | [remicks](https://github.com/remicks) |

Everyone with one of these roles uses two-factor authentication on GitHub.

## Privacy policy

LootDrop has no telemetry, analytics or advertising, and it has no account of its own. Finding free games needs the network, so LootDrop connects to these services:

- **Offer feeds:** GamerPower, the Epic Games Store and CheapShark, when you refresh and automatically every 20 minutes while LootDrop is open. You can change the interval or pause automatic refreshes in Settings.
- **Offer checks:** the Epic Games Store and Steam store pages and APIs, to confirm an offer is still free, plus store image servers for cover art.
- **Updates:** a quiet check of the public release list on GitHub about once a day while LootDrop is open (turn it off in Settings > Updates), and when you choose Check for updates. Files are downloaded only when you choose Install update or Download package.

These requests carry no personal information. Your wishlist, claimed games and settings stay on your PC. Store sign-in shortcuts open the store's own website in your browser. LootDrop never sees your store passwords or browser sessions and never claims games for you.

## Reporting a problem

If you think a signed LootDrop file was misused or is malicious, open an issue at [github.com/remicks/LootDrop-Windows/issues](https://github.com/remicks/LootDrop-Windows/issues). Don't attach the suspicious file itself; give its name, version and SHA-256 hash.
