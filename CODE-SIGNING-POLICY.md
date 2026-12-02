# Code signing policy

**Status: not signed yet.** LootDrop plans to apply to the [SignPath Foundation](https://signpath.org) free code signing program for open-source projects. Until signing starts, releases are unsigned and Windows may show "Unknown publisher". When signed releases start, this page will say:

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## What gets signed

Only files built from this repository:

- `LootDrop-v2-<version>-Setup.exe`
- LootDrop's own executable, in the installer and in the portable ZIP

Third-party files are never signed with the LootDrop certificate. Avalonia, SkiaSharp and the .NET runtime keep their publishers' signatures.

## How releases are built

- The source is public, licensed under [GPL-3.0](LICENSE).
- **Current process:** tester releases are built on the developer's PC with `Build-Tester-Releases.ps1`. The script stops if the dependency vulnerability audit fails, builds into a fresh folder and records SHA-256 checksums. The files are then uploaded to GitHub releases by hand, and GitHub Actions checks the uploaded files before announcing the release.
- **Before signing starts:** release builds will move to GitHub Actions, so every signed file is built from a commit on `main` on a GitHub-hosted runner. The signing step will run inside that workflow, and each signing request will need manual approval before the signed files are published.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [remicks](https://github.com/remicks) |
| Approvers | [remicks](https://github.com/remicks) |

Everyone with one of these roles uses two-factor authentication on GitHub and SignPath.

## Privacy policy

LootDrop has no telemetry, analytics or advertising, and it has no account of its own. Finding free games needs the network, so LootDrop connects to these services:

- **Offer feeds:** GamerPower, the Epic Games Store and CheapShark, when you refresh and automatically every 20 minutes while LootDrop is open. You can change the interval or pause automatic refreshes in Settings.
- **Offer checks:** the Epic Games Store and Steam store pages and APIs, to confirm an offer is still free, plus store image servers for cover art.
- **Updates:** only when you choose Check for updates. This reads the public release list from GitHub's API, and downloads files only when you ask.

These requests carry no personal information. Your wishlist, claimed games and settings stay on your PC. Store sign-in shortcuts open the store's own website in your browser. LootDrop never sees your store passwords or browser sessions and never claims games for you.

## Reporting a problem

If you think a signed LootDrop file was misused or is malicious, open an issue at [github.com/remicks/LootDrop-Windows/issues](https://github.com/remicks/LootDrop-Windows/issues). Don't attach the suspicious file itself; give its name, version and SHA-256 hash. Confirmed misuse will be reported to SignPath so the signature can be revoked.
