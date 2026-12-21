# LootDrop Windows 1.0.6

This release keeps the existing update feed and installer identity. It does not move the repository or change the current signing policy.

## Discord summary

- LootDrop now stops an update if the library cannot be saved. If a portable update cannot restart, it reports a successful rollback only when the old executable was restored.
- Portable copies no longer open the host library when their adjacent data folder is inaccessible, read-only, or linked.
- Save, apply, rename, or delete local filter presets. Rapid filter changes update the screen immediately and are saved together.
- Copy a feed health summary without paths, credentials, or raw errors.

## Updating

Use the signed release checksums from the same release. Close LootDrop before updating manually and keep a separate copy of your library first. Portable users should keep `LootDrop-Data` beside the executable. If the portable folder is unusable, copy the entire folder to writable local storage before opening it again.
