<div align="center">

![LootDrop — your free game radar](docs/presentation/cover.png)

**Windows x64 · Free & open source · GPL-3.0**

[Get LootDrop](https://github.com/remicks/LootDrop-Windows/releases/latest) · [Help](HELP.md) · [Report an issue](https://github.com/remicks/LootDrop-Windows/issues)

</div>

# LootDrop for Windows

A Windows desktop app by **Degenerates Inc.** for discovering free-game offers and tracking a local wishlist and claimed collection.

Find the current version, signed checksums, and release notes on the [latest stable release](https://github.com/remicks/LootDrop-Windows/releases/latest). See [Help](HELP.md) and the [theme/font security review](SECURITY-THEMES-FONTS-0.7.14.md).

## Find the loot. Keep the good stuff.

| Discover | Collect | Play |
| --- | --- | --- |
| Free-game and discount feeds, filters and freshness information. | Wishlists, claimed titles and a local collection. | Hand off to supported store launchers and choose something from your library. |

## In the app

![LootDrop wishlist with synthetic test records](docs/presentation/wishlist-synthetic.png)

![LootDrop appearance and fonts](docs/presentation/appearance-synthetic.png)

*Actual UI captures from v0.7.13 using synthetic test data; visual examples of the app, not current live offers or someone's personal library.*

## Get started

Choose the Windows x64 **Setup.exe** or **Portable-win-x64.zip** on the [latest stable release](https://github.com/remicks/LootDrop-Windows/releases/latest). Both include the runtime. For portable use, extract the entire ZIP to its own folder. See [Help](HELP.md) for instructions.

The current release has publisher-signed update checksums, not Windows Authenticode-signed executables. Windows may report an unknown publisher; verify the package using the [code signing policy](CODE-SIGNING-POLICY.md) and leave Windows security enabled.

## Features

- GamerPower, Epic Games and CheapShark feeds, with offline cache and source health.
- Compact grouped offers, destination previews, price/freshness details and local tracking.
- Steam store info in Details (genres, release, score) plus look-it-up links to Steam, PCGamingWiki, Nexus Mods, ModDB, HowLongToBeat, SteamDB and gameplay videos; time left on every card and a Hide claimed filter.
- Installed-game detection for Steam, Epic Games, GOG Galaxy and Ubisoft Connect, with Play buttons that hand off to the launcher, Install in Steam, your own play status and Pick something to play.
- Official store sign-in shortcuts that open your browser; LootDrop never collects store passwords or browser sessions and does not claim games automatically.
- Manual and configurable scheduled GitHub update checks, signed-checksum-verified installer/portable downloads, with installation only after explicit user action.
- Optional desktop sidebar with Windows-reserved screen space, display/edge selection and a single-column layout.
- New-offer notifications, auto-refresh pause/interval, refresh activity log, local problem reports, one copy at a time, in-app update installation, a global show/hide shortcut, back navigation, first-run setup and portable copies that keep their data with them.
- Resizable, remembered navigation; remembered window size and position; Sidebar and Quit in the navigation footer; optional taskbar button and quit confirmation; tray update checks and a tray status dot.
- Eight embedded Windows icon colors, independent icon selection and explicit themed desktop shortcuts.
- Embedded interface fonts, categorized Settings and rounded controls.
- Built-in themes, searchable Help, library export/import and recovery backups.
- Self-contained Windows x64 installer and portable packages.

## Safety and testing

Use the signed release metadata to verify downloads. Tests are not a security certification; use a disposable Windows account or VM for your first test, and leave antivirus and SmartScreen enabled.

Installed copies use `%LOCALAPPDATA%\LootDrop`. Portable packages keep their library and preferences in the adjacent `LootDrop-Data` folder; keep that folder beside the executable when moving or backing up a portable copy. If the folder cannot be opened for writing, LootDrop stops with an error rather than opening the host library.

## Build

Use the .NET 10 SDK. From PowerShell 7.2+:

```powershell
dotnet restore .\SecurityChecks\SecurityChecks.csproj -p:Configuration=Release --locked-mode
dotnet run --project .\SecurityChecks\SecurityChecks.csproj -c Release --no-restore
.\Build-Tester-Releases.ps1 -Target All
```

The installer is LootDrop Setup (`Setup\`), built by the same script with the portable ZIP embedded; its UI test runs during the build. The release script refreshes dependency advisories, fails on audit/restore errors and uses a fresh output directory. It does not install or launch the generated app.

[Detailed project notes](README-LootDrop.md) · [Build instructions](BUILD-FOR-TESTERS.md) · [Artwork provenance](Assets/Branding/PROVENANCE.md)

This repository contains Windows version 2 only. The beta and iOS fork are maintained separately. Company artwork remains identified in its provenance document; no license grant for it is implied by publishing the repository.





## Release notifications

Release notifications: [Discord announcements](DISCORD-RELEASES.md) wait for uploaded assets and disable all mentions.

## License

Copyright (C) 2026 remicks (Degenerates Inc.)

LootDrop is free, open-source software licensed under the [GNU General Public License v3.0](LICENSE). You may use, study, change and share it. Anyone who distributes a modified version must also make its source available under GPL-3.0. LootDrop is provided without any warranty; see the license for details.

Third-party packages (Avalonia, SkiaSharp) and bundled fonts keep their own licenses. The license covers the code, not the LootDrop or Degenerates Inc. names and artwork; see [artwork provenance](Assets/Branding/PROVENANCE.md). How release checksums are signed is described in the [code signing policy](CODE-SIGNING-POLICY.md).
