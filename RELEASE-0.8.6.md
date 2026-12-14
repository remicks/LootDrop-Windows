# LootDrop Windows v2 0.8.6 - tray and startup controls

Tester prerelease. This update keeps the Windows startup choice separate from how LootDrop opens.

## Discord summary

- One click on the tray icon opens or hides LootDrop. The right-click menu keeps Open, Hide, Settings, Pause auto-refresh, Check for updates, and Exit.
- Start with Windows and Start in tray are separate. Use Start in tray even with Windows startup off.
- Existing Windows startup registration is preserved, and updater restarts keep their intended visibility.

## Changes

- Windows startup remains opt-in and per user, with no administrator rights required.
- Start in tray defaults to off. Enable it to start a fresh LootDrop session hidden, including manual launches. An explicit `--tray` shortcut still works with both options off.
- Tray-only duplicate launches leave the running window alone; ordinary duplicates show it. Hiding from the tray does not strand open dialogs.
- The tester packages still use signed checksums, not Windows Authenticode. The existing installer and portable update paths are supported.

## Validation scope

The tagged Windows workflow runs the offline regression suites and existing setup packaging test with a synthetic installer fixture. The native Explorer tray and a real user's Windows sign-in are not part of the automated check.
