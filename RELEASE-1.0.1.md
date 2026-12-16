# LootDrop Windows 1.0.1

Stable update with the fixes from the 15 Dec 2026 review of 1.0.0. Your collection and device settings stay local.

## Discord summary

- Every copy moves to the Stable update channel once. For tester builds, use Settings > Updates.
- Start in the tray from Setup or the first-run wizard now really starts LootDrop in the tray at sign-in.
- Update checks also run while LootDrop sits in the tray, and a failed check is retried later.

## Update channel

- 1.0.0 said your update-channel preference was kept. In practice every copy was still on the old tester default, so the automatic check, the tray and one-click install kept offering tester builds.
- On the first start of 1.0.1, a copy on that old default moves to stable releases once. Discover shows a short notice with Open Updates and Dismiss, and Settings > Updates explains the change. Copies already on Stable stay there.
- To get tester builds again, open Settings > Updates and turn on Include tester prereleases. That choice is kept from then on and you won't see the notice again. New installs start on Stable.

## Fixes

- "Start in the tray" in Setup and the first-run wizard registers a tray start again instead of opening the full window at every sign-in. Setup keeps the mode of an existing startup entry.
- The daily update check no longer waits for the window to open: LootDrop looks 20 seconds after startup and then every hour whether a check is due, tray included. A failed check is retried after 1, 2, 4, 8 and 16 hours.
- Undo last restore turns off as soon as the library changes and points to Restore backup instead of failing later.
- The in-app updater updates the copy it runs from, so a copy without an Installed apps entry isn't installed a second time.
- Uninstall removes an empty Degenerate Apps Start menu folder. A failed portable-update rollback no longer leaves the folder without LootDrop.exe.
- Low graphics mode frees the cover images it drops. The update-channel switch, Restore appearance defaults and Review diagnostics match the rest of the app's look.

## Update trust

In-app updates verify signed release checksums. Windows executables remain unsigned and may show Unknown publisher.
