# LootDrop Windows v2 0.8.4 — new LootDrop Setup

This tester prerelease replaces the old Inno Setup installer with LootDrop Setup, a themed installer in LootDrop's own look, built like RustyLlama's. Your collection, themes and settings carry over from 0.8.3.

## Discord summary

- New LootDrop Setup in LootDrop's own look: welcome, install folder and switches, live progress, done.
- Setup updates an existing install in place, keeps your collection and settings, and takes over from the old installer.
- Uninstall from Windows Installed apps now runs LootDrop.exe --uninstall and still keeps your collection.

## LootDrop Setup

- **Same look as LootDrop:** a brand panel with the LootDrop logo and version, then Welcome → Where and how → Installing → All set. Cancel is at the bottom left; Back and Get started / Install / Finish at the bottom right.
- **Your choices:** install folder (default `%LOCALAPPDATA%\Programs\LootDrop`), Start menu shortcut, desktop shortcut, start LootDrop in the tray with Windows, and open LootDrop when setup finishes. Installs for this Windows user only; no administrator rights needed.
- **Updates in place:** setup finds an existing install, says it will update it, and keeps your collection and settings in `%LOCALAPPDATA%\LootDrop`. If LootDrop is running from that folder, setup asks you to exit it first. Setup won't install into a folder that has other files in it.
- **Takes over from the old installer:** an install made by the 0.8.3 or earlier installer is updated in the same folder, and its old uninstaller and Installed apps entry are removed, so LootDrop has a single entry in Installed apps.
- **Uninstall:** Windows Settings > Apps > Installed apps > LootDrop > Uninstall runs `LootDrop.exe --uninstall`. It removes the program files, shortcuts and start-with-Windows entry, and keeps your collection and settings.
- **In-app updates:** Install update on installed copies runs the new setup quietly and reopens LootDrop, as before. Updating from 0.8.3 works the same way.

## Validation and status

969 offline security/reliability/UI checks passed, including 57 new checks for setup's switches (including the old installer's), install folder rules, the payload (unsafe paths, a missing or duplicate LootDrop.exe, the wrong version, and never installing LootDrop-Data), updating with rollback, the Installed apps entry, shortcuts, start with Windows, taking over an Inno install, and uninstall keeping your own files. The release build runs setup's UI test: it walks every page, takes over a fake Inno install, installs into a scratch folder with test registry keys, saves a picture of each page and uninstalls, then runs the quiet update that 0.8.3's Install update starts (with the old installer's switches) over another fake Inno install; it passed. 27 announcement tests and 1035 published resource checks passed.

Setup is larger than the old installer (about 100 MB instead of 38 MB) because it carries its own runtime for the new look as well as the portable ZIP.

Not validated: a real in-app update from 0.8.3 to this version on a real install (the quiet update is covered only by the UI test's scratch install), and installing on a clean PC. LootDrop is still not code-signed, so Windows may show "Unknown publisher"; [CODE-SIGNING-POLICY.md](CODE-SIGNING-POLICY.md) explains how to check a download.
