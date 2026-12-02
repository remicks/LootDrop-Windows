# LootDrop Windows v2 0.7.16 — navigation and quality-of-life

This tester prerelease brings the navigation and quality-of-life changes from Rusty's PC Toolkit (RMPCS 0.14.11–0.14.16) and RustyLlama 0.1.15 to LootDrop. Library data, themes, fonts and feeds are unchanged from 0.7.15.

## Discord summary

- Resizable, remembered navigation, plus remembered window size and position across displays.
- Sidebar and Quit at the bottom of the navigation; optional taskbar button and quit confirmation.
- Tray menu Check for updates, and a tray status dot for refreshing, feed problems and new offers.

## Navigation

- Drag the divider between the navigation and the page to resize it (160–360 px), or focus the divider and use the Left and Right arrow keys. The width is remembered. Settings › Window & layout shows the current width and has Reset navigation width. Compact icon-only navigation and desktop sidebar mode keep their fixed layouts and hide the divider.
- The bottom of the navigation has Sidebar (turns on desktop sidebar mode, which was only a switch in Settings) and Quit (fully exits instead of going to the tray). The installed version is shown in the bottom corner. Both buttons stay available as icons in compact navigation.
- Each collection page shows a short description under its title.

## Window options

- LootDrop remembers its window size, position and maximized state. If that display is no longer connected, or only a sliver of the window would be visible, the window opens on a connected display instead. Restoring from the tray and display changes also bring a stranded window back on-screen. Placement is best effort and can never stop LootDrop from opening. Turn it off in Settings › Window & layout.
- Settings › Startup & tray adds Show a taskbar button (without one, minimizing always goes to the tray) and Ask before quitting (a plain confirmation with the themed icon; it applies to Quit, the tray menu's Exit and the window's close button when it does not go to the tray). Windows shutdown and sign-out are never held up.
- These are device preferences: collection export leaves them out and import keeps this PC's values.

## Tray

- The tray menu has Check for updates directly above Exit. It opens Settings › Updates and runs the same manual check; downloading still requires your choice and nothing is installed automatically.
- The tray icon shows a small status dot: blue while refreshing, amber when a feed had a problem, green when new offers arrived while LootDrop was hidden. The tooltip lists every state that applies. Opening LootDrop clears the green dot.

## Fixes

- Help showed a hard-coded 0.7.11 version; it now shows the running version.
- README listed both nine and four embedded fonts; the stale line was removed.

## Validation and status

768 offline security/reliability/UI checks passed, including 47 new checks for navigation width limits, window placement on disconnected and negative-coordinate displays, taskbar/exit options, the quit confirmation dialog, footer actions, page descriptions, tray status priority, badge and tooltip length, and export/import of the new device preferences. Rendered headless screenshots were reviewed for the navigation footer and Settings. All 27 Discord announcement tests passed. A separate 62-check native Windows docking run passed on three monitors and restored every original work area. 834 published-resource checks verified the native icon groups and asInvoker manifest. Locked restores refreshed dependency advisory data with no package or lock changes. Inno Setup 7 compiled the installer; installation was not performed. Evidence is under audit-evidence/0.7.16/. This remains an unsigned tester prerelease. A real desktop launch with the new window and tray options, clean install/update/uninstall, screen-reader checks, physical hotplug/mixed-DPI changes and extended use still need coverage. Passing tests are not a security certification. Every published build is announced in Discord after uploads finish, with all pings disabled.
