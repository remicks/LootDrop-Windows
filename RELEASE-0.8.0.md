# LootDrop Windows v2 0.8.0 — notifications, in-app updates and portable copies

This tester prerelease brings eleven features from Rusty's PC Toolkit (RMPCS) and RustyLlama to LootDrop. Your collection, themes and settings carry over from 0.7.x; existing users don't see the new setup wizard.

## Discord summary

- New-offer popups while LootDrop is in the tray, plus pause and interval controls for auto-refresh.
- Install updates from inside the app, a Ctrl+Alt+D show/hide shortcut, and only one copy running at a time.
- Portable copies keep their data with them, a first-run setup, back navigation and local problem reports.

## Staying informed

- **New-offer notifications:** when new free games arrive while LootDrop is in the tray, a small themed popup in the corner of your main display names up to three of them. Click it to open Discover. It never takes focus, closes after ten seconds and waits while a full-screen game, presentation or Focus quiet time is running. On by default; turn it off in Settings › General.
- **Auto-refresh pause and interval:** check every 10, 20 (default), 30 or 60 minutes. Pause from Settings › General, the tray menu or the status card button; manual Refresh still works, and a grey dot on the tray icon shows the pause.
- **Refresh activity:** a new Settings › Activity & reports page lists the last refreshes, what started them, each feed's result and how many offers were new.

## Getting around

- **Back navigation:** Alt+Left, the keyboard Back key and the mouse Back button return to the previous page. Back only changes pages; it never undoes anything.
- **Show/hide shortcut:** Ctrl+Alt+D works from any app (or Ctrl+Alt+G, Ctrl+Alt+F, Ctrl+Shift+F10, or None in Settings › Startup & tray). LootDrop warns if another app already uses it.
- **Tray click:** clicking the tray icon now shows or hides LootDrop. Right-click still opens the menu.

## Reliability and updates

- **One copy at a time:** opening LootDrop while it is already running brings the running copy forward instead of starting a second copy that could overwrite your collection. A portable copy with its own data folder can still run alongside the installed one.
- **Problem reports:** unexpected errors and freezes over three seconds are saved as short local reports (version, Windows version and the error, never your collection), and LootDrop keeps running where it can. See, open or delete them under Settings › Activity & reports. Nothing is uploaded.
- **Install updates from the app:** on the installed copy, Install update downloads the new installer from GitHub, checks its SHA-256, asks you to confirm, then closes LootDrop, installs the update and reopens it. Portable copies keep the download-only option. Builds remain unsigned, so SmartScreen may ask.

## Setup and portable copies

- **First-run setup:** a new LootDrop opens a three-step setup for theme and font, the platforms and stores you play, and tray/startup/notification/refresh choices. Nothing is saved until Finish; Later asks again next time. Run it again from Settings › General.
- **Portable data:** the portable ZIP now includes a LootDrop-Data folder. While it sits next to LootDrop.exe, the portable copy keeps its collection, settings, backups, wallpapers and reports there, so it works from a USB stick. The first time a new portable copy opens on a PC with an installed collection, it offers to copy that collection in; the original is untouched. Installed copies and older unzipped copies without the folder keep using the per-user folder.

## Validation and status

818 offline security/reliability/UI checks passed, including 46 new checks for portable data resolution and migration, single-instance locking and show requests, problem report contents and pruning, the activity log, shortcut choices, notification timing and text, tray pause priority, installer relaunch switches, back navigation, auto-refresh controls, notifications on and off, tray toggling, the Activity & reports page and the setup wizard. All 27 Discord announcement tests and 884 published icon/manifest resource checks passed. The portable ZIP was checked to contain the LootDrop-Data folder and the installer payload to exclude it. Docking code is unchanged since the 62-check native multi-monitor run on 0.7.16. Inno Setup 7 compiled the installer; installation was not performed and this build was not launched locally. Evidence is under audit-evidence/0.8.0/. This remains an unsigned tester prerelease. Real-desktop behavior of the popup, shortcut, in-app install and portable migration still needs hands-on testing. Passing tests are not a security certification. Every published build is announced in Discord after uploads finish, with all pings disabled.
