# LootDrop Windows v2 0.8.5 — safer setup, cleaner updates, faster saves

This tester prerelease fixes what a review of 0.8.4 found: LootDrop Setup handles errors and small screens better, in-app updates clean up after themselves, and saving and refreshing are faster. Your collection, themes and settings carry over from 0.8.4.

## Discord summary

- Setup handles unexpected errors, reopens LootDrop if an update fails, and fits small screens.
- Downloaded updates are deleted after they install, so they no longer pile up (or fill a USB stick).
- Saving, refreshing offers, covers and Steam price checks are faster.

## LootDrop Setup

- **Safer releases:** the setup you download no longer has the test switches (`--ui-test`, `--payload`). They exist only in a separate test build that the release build uses to run its UI test.
- **Errors:** any unexpected error ends on the All set page with the reason and a failure exit code, instead of closing setup.
- **Failed updates:** if a quiet in-app update fails or is refused, setup reopens the LootDrop that is still installed (which says the update didn't finish) and stays open with the reason.
- **Small screens:** the window shrinks to fit the screen, pages scroll, it can be resized, the log scrolls, Enter presses the main button and Esc cancels.

## Updates

- Downloaded update files in `Updates\` are deleted in the background when LootDrop starts, after it reports how the last update went.
- The update dialog, the download folder picker and Help no longer call releases "unsigned": the checksum list is signed. There just isn't an Authenticode certificate yet.
- The update check ignores four-part version tags, which it would otherwise offer forever.

## Faster

- Saving the library (on every filter click and toggle) no longer re-reads library.json and today's backup each time.
- Merging feeds indexes the current offers once instead of rescanning the list for every game.
- Covers are kept in a small in-memory cache, so a refresh doesn't download them all again. They're checked and decoded off the UI thread.
- Steam price checks are cached per game for an hour.

## Tidier

- Avalonia template leftovers, an unused package and unused images were removed, and the Degenerates Inc. emblem is now 80 KB instead of 1.2 MB.
- Themed desktop shortcuts, Start with Windows and setup now share one shortcut, startup and version helper, so they always write the same entries.
- A build workflow now checks every pull request and push to main: locked, audited restore, Release builds of LootDrop and LootDrop Setup, the regression checks and the announcement tests.

## Validation and status

974 offline security/reliability/UI checks and 27 announcement tests passed. The release build ran setup's UI test in a test build of the same setup and payload: every page, taking over a fake Inno install, install, uninstall and the quiet update path, with test registry keys and a scratch folder.

Not validated: a real in-app update from 0.8.4 on a real install, and installing on a clean PC. LootDrop is still not code-signed, so Windows may show "Unknown publisher"; [CODE-SIGNING-POLICY.md](CODE-SIGNING-POLICY.md) explains how to check a download.
