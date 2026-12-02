# LootDrop Windows v2 0.8.2 — installed games, Play and play status

This tester prerelease is the second step of the LootDrop roadmap: from claiming a free game to actually playing it. Your collection, themes and settings carry over from 0.8.1.

## Discord summary

- Claimed games installed by Steam, Epic, GOG Galaxy or Ubisoft Connect now show Installed and a Play button.
- Track each claimed game as Not started, Playing or Finished.
- Can't decide? Claimed Backlog has Pick something to play.

## Play it

- **Installed games:** LootDrop reads the install lists that Steam (every library folder), Epic Games, GOG Galaxy and Ubisoft Connect keep on this PC, and marks claimed games that are installed. A Steam claim link matches only that exact Steam app; otherwise the name must match exactly (spacing, case and symbols are ignored), and the launcher of the offer's own store wins when two have it. DLC, add-ons and unfinished installs are skipped. Nothing leaves this PC; turn it off in Settings › General.
- **Play:** asks the launcher to start the game through its own link (GOG games open in GOG Galaxy, where you press Play). LootDrop never runs game files, and only Steam, Epic, GOG Galaxy and Ubisoft links built from checked IDs can be started.
- **Install in Steam:** a claimed Steam game that isn't installed gets a button that opens Steam's install dialog. Epic, GOG and Ubisoft don't offer a dependable link for this, so open those launchers yourself.

## Your backlog

- **Play status:** set Not started, Playing or Finished in Details. It's saved with your collection, shown on the card, and starting a game you haven't begun marks it Playing.
- **Pick something to play:** on Claimed Backlog, opens a random claimed game you haven't finished, preferring installed ones. Claimed Backlog checks the launchers again when you open it, so newly installed games appear.

## Validation and status

875 offline security/reliability/UI checks passed, including 31 new checks for reading Steam (all library folders, fully installed only), Epic (DLC, partial installs, unsafe IDs and broken manifests skipped), GOG Galaxy and Ubisoft Connect install lists from fixture folders, exact and spacing-insensitive name matching, Steam app-ID matching, preferring the offer's own launcher, the allow-list of launcher links, Install in Steam, saving and cleaning play status, Play handing off and marking a game Playing, the Details play status, Pick something to play skipping finished games, and turning detection off. All 27 Discord announcement tests and 941 published icon/manifest resource checks passed. Inno Setup 7 compiled the installer; installation was not performed and this build was not launched locally. Evidence is under audit-evidence/0.8.2/. This remains an unsigned tester prerelease. Detection against real launchers and the Play hand-off still need hands-on testing. Passing tests are not a security certification. Every published build is announced in Discord after uploads finish, with all pings disabled.
