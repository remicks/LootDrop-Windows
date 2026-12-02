# LootDrop Windows v2 0.8.1 — game info, mod links and Hide claimed

This tester prerelease is the first step of the LootDrop roadmap: helping you decide whether a free game is worth grabbing and where to read more or find mods. Your collection, themes and settings carry over from 0.8.0.

## Discord summary

- Details now shows Steam store info for the game: genres, release date, developer and score.
- One-click look-ups on Steam, PCGamingWiki, Nexus Mods, ModDB, HowLongToBeat, SteamDB and YouTube.
- Cards show time left on each offer, and a new Hide claimed switch tidies Discover.

## Is it any good?

- **About the game in Details:** when you open Details, LootDrop asks Steam's public store for the game's genres, release date, developer, Metacritic score and number of Steam recommendations, with a short description. When the claim link is a Steam page, that exact app is used. Otherwise only a Steam game with exactly the same name is accepted, so soundtracks, demos and similar names are skipped rather than guessed. Details says which way the game was matched. No account is used and nothing about your collection is sent. Turn it off in Settings › General.
- **Look it up:** buttons in Details open the game in your browser on Steam, PCGamingWiki (fixes, settings, performance and ultrawide), Nexus Mods and ModDB (mods), HowLongToBeat, SteamDB (price history) and YouTube (gameplay). LootDrop builds every address itself from the game's name on a fixed site, so nothing from a giveaway feed decides where the button goes. It never downloads or installs mods.

## Tidier browsing

- **Time left on cards:** the value line now reads like "$14.99 value · 3 days left" or "Ends in 5 h"; Details shows the same.
- **Hide claimed:** a switch next to Sort hides games you've marked claimed from Discover, Highest Value and Recently Added. Claimed Backlog and All Games still show them, and the choice is remembered.

## Validation and status

844 offline security/reliability/UI checks passed, including 26 new checks for giveaway-name cleaning, exact-name Steam matching (partial names, duplicates, soundtracks and demos rejected), app IDs taken only from real Steam links, plain-text store details, time-left wording, every look-it-up address staying on its fixed HTTPS site, Details showing store info and opening the right pages, the Steam info switch stopping lookups, Hide claimed affecting only Discover-style pages, and problem reports written in the same millisecond staying in order (a 0.8.0 ordering bug found by these runs and fixed here). All 27 Discord announcement tests and 910 published icon/manifest resource checks passed. Inno Setup 7 compiled the installer; installation was not performed and this build was not launched locally. Evidence is under audit-evidence/0.8.1/. This remains an unsigned tester prerelease. Live Steam answers and the look-it-up sites still need hands-on testing; Steam's store data is an unofficial public endpoint, so Details falls back quietly if it changes. Passing tests are not a security certification. Every published build is announced in Discord after uploads finish, with all pings disabled.
