# LootDrop Windows v2 0.7.17 — first-launch window fit

This tester prerelease makes LootDrop's first window fit your screen. Everything from 0.7.16 (resizable navigation, remembered window placement, footer Sidebar and Quit, taskbar and quit options, tray update checks and status dot) is unchanged.

## Discord summary

- The first window now fits above the taskbar and opens centered on your main display.
- Also applies when Remember window size and position is off, or the remembered display is gone.
- Includes all 0.7.16 navigation and quality-of-life options.

## Window fit

- On a first launch, or whenever there is no remembered placement to restore, LootDrop opens at its default 1280 × 850 size shrunk to fit the work area of your main display with a small margin, centered on it. Previously, on scaled displays (for example 1080p at 125–150%), the default window could extend below the taskbar.
- The window never shrinks below its usual minimum unless the display itself is smaller. A remembered size and position still take priority.
- Placement remains best effort and can never stop LootDrop from opening.

## Validation and status

771 offline security/reliability/UI checks passed, including three new checks for the default window fit on scaled, negative-coordinate and undersized displays. All 27 Discord announcement tests and 837 published icon/manifest resource checks passed. Docking code is unchanged since the 62-check native multi-monitor run on 0.7.16. Inno Setup 7 compiled the installer; installation was not performed and this build was not launched locally. Evidence is under audit-evidence/0.7.17/. This remains an unsigned tester prerelease. Passing tests are not a security certification. Every published build is announced in Discord after uploads finish, with all pings disabled.
