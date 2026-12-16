# LootDrop Windows 1.0.4

Stable appearance and managed update release. The interactive installer and legacy silent update options are unchanged.

## Discord summary

- Explore 53 shared themes with preferred, dark and light modes, four bundled backdrops, 20 offline font families and six Windows font choices. Preview before saving; existing selections and personal wallpapers are preserved.

- Setup can now accept a strict, no-window update for a verified existing installation. It refuses missing, mismatched or busy installs and never installs a new copy in this mode.
- The strict mode updates the installed executable and recorded version only. It keeps your data, settings, shortcuts and startup choice, and does not launch LootDrop.

## Managed update contract

The Setup executable (verified against the signed release checksums) accepts `--quiet-update-only --expected-install-dir <fully qualified path> --expected-installed-version <major.minor.patch>` with no extra switches. It requires one current-user registration matching the path, installed version and existing owned executable manifest. It verifies the target again immediately before replacing the executable and rolls the replacement back on failure. Exit 0 is verified success, 1618 is busy, and 1603 is refusal or failure. Never use this mode to attempt repair or a new install. The caller still must verify the downloaded setup against the signed release checksums.

If Windows itself cannot restore the verified prior executable after an unsuccessful swap, Setup preserves it beside the installed file as a LootDrop-quiet-recovery-*.exe backup. Do not treat a failed update as installed; repair from the previously verified package or contact support before replacing files.
