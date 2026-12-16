# LootDrop version 2 — Help

## Start here

1. Open Discover Games and choose Refresh.
2. Search or select platforms/stores to narrow the offers.
3. Hover over a card's small icons for explanations, or click Details for the full offer.
4. Choose Open website, review the destination preview, then confirm only if the address looks right. Check the final price on the store.
LootDrop finds offers and tracks your choices. It never signs in or claims games for you.

## Status icons: address, price and time

Address icon ↗: the HTTPS address is supported. This does NOT prove the page works, the destination is trustworthy, or the game is free. ⊘ means the address is blocked/unavailable; … means checks are pending.
Price icon ✓: a supported store catalog supplied free-price evidence. ? means price unverified; ! means unavailable/expired/flagged. It is never a checkout guarantee.
Time icon ◷: cached or saved-only information; refresh is required. ! means the listed expiration has passed.
Hover for explanations, or click any status icon to open offer details. Icons have accessible text labels and can be reached using Tab.

## Why is Open website disabled?

Cached and saved-only offers must return in a fresh live feed before they can open. Expired offers, unsupported addresses, your not-free flags and rejected store checks also disable opening.
Click Details to see the reason. Refresh if needed; do not treat an old cached listing as a current promotion. A live but unverified price still requires your own checkout check.

## Offer details, regions and price checks

Details shows the provider, platform, actual destination domain and full supported URL, expiration, last provider refresh, last address-format check and last available price check. The full description and your local flags are here too.
Supported Steam/Epic price checks use the US catalog. Regional/account eligibility may differ. No recorded price-check time means there is no recorded catalog response for this listing. A cached Epic catalog can retain its original check time.
Address checks are local format checks, not downloads of arbitrary claim pages.

## Game info, mods and look-it-up links

Details now has an About the game section. When you open Details, LootDrop asks Steam's public store for that game's genres, release date, developer, Metacritic score and number of Steam recommendations. The Steam app comes from the claim link when it is a Steam page; otherwise LootDrop accepts only a Steam game with exactly the same name (soundtracks, demos and similar names are skipped), so an unrelated game is never shown. Editions and platforms can still differ from the giveaway. No account is used and nothing about your collection is sent. Turn it off in Settings > General.
Look it up opens the game in your browser on Steam, PCGamingWiki (fixes, settings and performance), Nexus Mods and ModDB (mods), HowLongToBeat, SteamDB (price history) or YouTube (gameplay). LootDrop builds each address itself from the game's name; it never downloads or installs mods.
Cards show the advertised value with the time left, such as 3 days left or Ends in 5 h. Hide claimed, next to Sort, hides games you've marked claimed from Discover, Highest Value and Recently Added; Claimed Backlog and All Games still show them.

## Installed games, Play and Pick something to play

LootDrop reads the install lists that Steam, Epic Games, GOG Galaxy and Ubisoft Connect keep on this PC. Claimed games that are installed show Installed and the launcher's name on their card and in Details. A Steam claim link matches only that exact Steam app; otherwise the installed game's name must match exactly (spacing, case and symbols are ignored). If two launchers have it, the one from the offer's store is used. Nothing leaves this PC. Turn detection off in Settings > General.
Play asks the launcher to start the game through the launcher's own link; GOG games open in GOG Galaxy, where you press Play. LootDrop never runs game files itself. Starting a game you haven't begun marks it Playing. A claimed Steam game that isn't installed offers Install in Steam, which opens Steam's install dialog. Other launchers don't offer a dependable link for that, so open them yourself.
In Details, set your play status: Not started, Playing or Finished. It is saved with your collection. Claimed Backlog has Pick something to play, which opens a random claimed game you haven't finished, preferring installed ones. Claimed Backlog checks the launchers again when you open it.

## Wishlist, claimed games and not-free reports

♡ / ♥ adds or removes an offer from your Wishlist. □ / ✓ manually marks it claimed or undoes that mark; LootDrop cannot see your store account. Each button's hover text describes its current action.
Use No longer free inside Details to hide a bad offer from Discovery on this PC. You can undo the flag there. This is a local flag, not a report sent to a provider.
Opening a website never marks an offer claimed automatically.
Opt in to expiry reminders in Settings > General. While LootDrop runs, it groups current wishlisted offers ending within 24 hours (shown in your local time). The app uses local dedupe and a six-hour cooldown without changing feed polling or accessing store accounts.

## Feeds, offline cache and source health

Hover over the Feeds button for each provider's status and last success. Click it for details and Retry buttons that contact only the selected provider. A warning indicates a source problem or unreadable cache.
If a source fails, its last successful results may remain visible with a Stale data label and disabled opening. Healthy sources continue updating. A successful empty response retires that source's cached offers. Refresh normally runs every 20 minutes while the app is running.

## Duplicate groups and separate store routes

Matching full titles are grouped so related offers stay together. Expand/collapse the group to view the separate cards. Every card keeps its own provider, destination, expiration and personal flags.
Edition and DLC names are not stripped. Grouping is a convenience, not proof of identical products. Marking one route claimed does not mark another route claimed. If an older record cannot be matched confidently, it stays separate.

## Search, filters and estimated value

Type in the search box to match titles, descriptions or platforms. Platform buttons can be combined. A normal store click selects one store; hold Ctrl to select several. All clears that filter category. Sort by newest, advertised value, expiration or title.
Hover over All Platforms for live counts. Savings/value figures use providers' advertised retail prices and are estimates—not money paid, verified savings or account ownership.

## Backups, export, import and recovery

Settings contains Export library, Import / review and Restore backup. Before the first library change each UTC day, a snapshot is saved; the 20 newest managed snapshots are kept.
Import/restore shows offers added, removed and changed, and which preference categories are preserved before replacing saved offers and named themes. Undo last restore uses the verified local safety snapshot, but will not overwrite later library changes. Cancel leaves the collection unchanged. Existing bytes are backed up first. Imported wallpaper paths and device/startup preferences are not applied.
Exports contain collection information and links. They are not encrypted; share deliberately. A damaged backup can stop saving rather than silently replacing your only recovery copy.

## Themes, wallpaper and performance

Themes offers 53 shared presets, each with preferred, dark and light modes. Preview a preset or adjust HEX/RGB, then choose Save preview or Discard preview. Personal wallpapers stay in place; four shared themes include bundled backdrops when no personal image is set.
Wallpaper is optional and copied to the managed local folder. Low graphics mode disables covers/wallpaper. Software rendering is available for driver problems and takes effect after restart. Large or unsupported images are rejected for safety.

## Tray, startup and keyboard access

Settings > Window & tray controls minimize/close-to-tray behavior. Use Quit at the bottom of the navigation, or the tray menu's Exit, to fully quit. Turn on Ask before quitting for a confirmation first. Turn off Show a taskbar button to keep LootDrop out of the taskbar; minimizing then always goes to the tray. Start with Windows is opt-in and uses this Windows user's startup entry; enabling it does not require administrator access. Choose Start in tray separately to make fresh launches open in the tray, including manual launches while Windows startup is off. It defaults to off, so ordinary fresh launches still open the window unless you opt in. For an always-tray shortcut, append ` --tray` after the quoted executable path in its Target (for example, `"C:\Apps\LootDrop\LootDrop.exe" --tray`). If LootDrop is already running, an unflagged launch shows it; an explicit `--tray` launch leaves it alone.
Click the tray icon to show or hide LootDrop. Right-click it for Open, Hide, Settings, Pause auto-refresh, Check for app updates and Exit. Check for app updates opens Settings > Updates and runs a check; nothing is downloaded or installed without your choice. A small dot on the tray icon shows status: blue while refreshing, amber when a feed had a problem, green when new offers arrived while LootDrop was hidden. Hover over the icon for details; opening LootDrop clears the green dot.
F1 opens Help. Alt+Left or the mouse Back button returns to the previous page. Tab and Shift+Tab move between controls; Enter/Space activate buttons. Escape closes offer details. Use the visible Details button if hover is inconvenient. Compact sidebar buttons retain hover names.

## Store sign-in shortcuts and remembered sessions

LootDrop never collects, stores or transmits your store passwords, cookies or sign-in tokens. Sign-in happens in your default browser, which sends your credentials securely over the internet to the store or its chosen identity provider. Remembered sessions and saved passwords are managed by your browser/store, not LootDrop; browser sync may copy them to your browser account if enabled.
Use the same browser profile when opening offers. Choose the store's Remember me option on a trusted personal computer. Private browsing, session expiry and security checks can require another login. LootDrop cannot detect whether you are signed in, bypass two-factor authentication or claim games automatically. Check the final address before entering credentials. To sign out, use the store website; manage saved passwords and sync in your browser settings.

## Checking and downloading app updates

Open Settings > Updates and choose Check for app updates, or use the tray. The page shows the current and available versions, copy type, channel and last successful check. Automatic checks run about once a day by default, also while LootDrop waits in the tray, and can be turned off; a check that fails is tried again later. Stable releases are the default; turn on Include tester prereleases to also get tester builds, which arrive sooner but are less tested. A copy that was on the old tester default is moved to stable releases once, with a notice; after that your channel choice is kept.
If a newer supported release exists, read its notes, select the installer or portable ZIP, then choose Download package and a local folder. Existing files are not overwritten; use another folder if necessary. Cancel stops the transfer.
In-app downloads and installs require the signed release checksums. LootDrop verifies the checksum signature and the package SHA-256 before allowing the transfer to finish. Windows executables are not Authenticode-signed and may show Unknown publisher. Download package saves the file without running it. Install update requires confirmation and is only enabled for a compatible, updatable copy.
On the installed copy, Install update downloads the installer, checks its SHA-256 and asks you to confirm; LootDrop then closes, installs the update and reopens with your collection and settings. Portable or unzipped copies download the new ZIP instead; extract it over the old copy. Keep antivirus/SmartScreen enabled.
GitHub receives your network address for checks/downloads; no store credentials or collection data are sent. A GitHub error is shown as a failed check, not a claim that you are up-to-date. Only supported numeric version tags among the 100 recent published releases are considered. The release page remains available if packages are missing or unsupported.

## App icons and themed desktop shortcuts

Themes > App icons contains Midnight Purple, Electric Blue, Neon Cyan, Emerald Green, Crimson Red, Sunset Orange, Hot Pink and Royal Gold. Choose one independently of the app theme, or keep Match app theme. Your choice is saved on this PC and is retained when you import a collection.
The window and system-tray icons follow this choice. Windows may retain a pinned shortcut's own icon; choosing a running-app icon does not rewrite existing pins or shortcuts.
In the installed or portable build, Create separate themed desktop shortcut makes a new color-named shortcut. Existing shortcuts are not overwritten. Moving a portable EXE can break a shortcut that points to its old location. Windows controls taskbar pinning; use the newly created shortcut to pin your chosen color.
All eight colors are also available through a shortcut's Properties > Change Icon: browse to LootDrop.exe and select a variant. You do not need loose .ico files. The executable's default Explorer icon stays Purple. No registry or startup change is made.

## Desktop sidebar mode: reserved screen space

Choose Sidebar at the bottom of the navigation, or turn on Settings > Window & tray > Desktop sidebar, to pin LootDrop to the left or right edge and ask Windows to reserve that strip of your selected display. Other maximized apps use the remaining work area. Ordinary windows remain movable, and fullscreen games or Windows system screens can cover the sidebar. This is not a security boundary.
Choose Current display to capture the display LootDrop is on when docking starts, or choose a specific display. Width choices use logical pixels and may be reduced to leave room for other apps. If the display is unplugged, the primary display is used; if it is too small, docking turns off safely.
Use the page menu at the top for Discover, collections, Settings, Themes and Help. Platforms & stores expands the filters. The arrow button returns to the normal window; the dash hides to tray. Hiding, minimizing or exiting releases the reservation. Restoring from tray reserves space again if enabled. Docking remembers your preference on this PC; importing a collection cannot enable it.
No administrator access, new network requests or Windows security changes are needed. Explorer restarts and display/DPI changes trigger a fresh position negotiation. If negotiation fails, LootDrop releases its reservation and returns to a normal window.

## Settings categories, fonts and rounded controls

Settings starts with General, Window & tray, Appearance, Updates, and Help & About, followed by Library & backups and Activity & reports. Pick a category in the left submenu; compact navigation and desktop sidebar mode use a category dropdown. Only the relevant options are shown. Each page also shows a short description under its title.
Resize the navigation by dragging the divider between it and the page, or focus the divider and use the Left and Right arrow keys; the width (160–360 px) is remembered, and Window & tray has Reset navigation width. LootDrop also remembers its window size and position; if that display is no longer connected, it opens on one that is. Turn off Remember window size and position in Window & tray to always open at the default size. The default size is shrunk to fit above the taskbar and centered on your main display. The bottom of the navigation shows the installed version.
Appearance offers 20 shared offline typefaces and six Windows font choices. Outfit remains the default. Select a typeface for an instant preview throughout the interface, then Save font or Discard font preview. Bundled fonts work offline without installing fonts into Windows. The choice stays on this computer and collection imports preserve it. Additional font licenses and a reviewable local diagnostic summary are available under Help & About. Themes & app icons opens the existing theme page.
Pill-shaped switches control on/off preferences; rounder checkboxes keep their checkmarks for selections. Click a switch or its label, or focus it and press Space. A visible keyboard focus outline remains available. Low graphics mode disables the new switch animations. Changing fonts or navigating Settings does not enable Windows startup, download updates or turn on desktop docking.

## Auto-refresh, notifications and the show/hide shortcut

LootDrop checks the feeds every 20 minutes by default. Settings > General can change that to 10, 30 or 60 minutes. Pause automatic refresh there, in the tray menu or with the button in the status card; Refresh still works by hand, and a grey dot on the tray icon shows the pause.
When new free games arrive while LootDrop is in the tray, a small popup appears in the corner of your main display for ten seconds. Click it to open Discover, or turn it off in Settings > General. It never takes focus and waits while a full-screen game, presentation or Focus quiet time is running.
Settings > Window & tray has a show/hide shortcut that works from any app: Ctrl+Alt+D by default, or Ctrl+Alt+G, Ctrl+Alt+F, Ctrl+Shift+F10 or None. If another app already uses it, LootDrop tells you; choose another. Only that one key combination is registered with Windows.

## Activity, problem reports and one copy at a time

Settings > Activity & reports lists recent refreshes: when they ran, whether you, startup or the timer started them, how many offers each feed returned, how many were new and which feed failed. Clear activity empties the list.
If LootDrop hits an unexpected error or stops responding for more than three seconds, it saves a short report there and keeps running where it can. Reports contain the version, Windows version and the error, not your collection, and are never uploaded. Open reports folder to send one to the developer; Delete reports removes them. The 20 newest are kept.
Only one LootDrop runs for each data folder. Opening it again, from a shortcut or Start, brings the running copy forward instead of starting a second one that could overwrite your collection.

## First-run setup and portable copies

A new LootDrop opens a three-step setup: theme and font, the platforms and stores you play, then tray, startup, notifications and refresh timing. Nothing is saved until Finish; Later asks again next time. Run it again from Settings > General.
The portable ZIP includes a LootDrop-Data folder. While that folder is next to LootDrop.exe and writable, the portable copy keeps its collection, settings, backups, wallpapers and reports there, so it can run from a USB stick; the status card says Saved with this portable copy. The first time a new portable copy opens on a PC with an installed collection, it offers to copy that collection in. The original is left untouched. Move the LootDrop-Data folder aside to use the normal per-user folder instead. Installed copies always use the per-user data folder; fresh installations default to %LOCALAPPDATA%\Degenerate Apps\LootDrop. Existing installs are updated in place. Start-menu links appear under Degenerate Apps if selected.

## Privacy and safe testing

Collection data, cache, themes and backups stay under the version 2 LootDrop local-data folder (or a portable copy's LootDrop-Data folder). The iOS fork and beta have separate projects/data. There is no store login, password storage, cloud sync, automatic claim or diagnostic upload.
Public HTTPS sites can still be malicious or redirect elsewhere. Inspect the browser's final address and price. Do not disable antivirus or SmartScreen for an unsigned test build.
If something fails, note the provider message, app version and steps. Review any exported files before sharing them.