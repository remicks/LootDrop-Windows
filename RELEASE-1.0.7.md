# LootDrop Windows 1.0.7

This maintenance update focuses on preserving your collection and making failures visible. It retains the existing update feed, installer identity and signing policy.

## Discord summary

- Library and recovery files are validated before being loaded or replaced. Unsupported or damaged files are preserved rather than silently overwritten.
- Import and export reject unsafe destinations, incompatible library files and oversized fields. Exports are committed atomically, and reviewed recovery keeps a safety snapshot.
- Malformed giveaway feed responses no longer retire the previous valid listings. Valid empty feeds still work normally.
- A failed library save remains visible with Retry, and export will not misleadingly report success from stale saved data.
- Quiet uninstall releases the same instance lock without relying on the removed self-contained runtime, reports a successful removal correctly, and keeps the collection and unrelated files.

## Verification

Native Windows regression checks, reviewed import/export and save retry, tray and AppBar lifecycle, and an actual offline disposable-VM installation and quiet uninstall were exercised. Installer staging, checksum signing and release checks are separately required before publishing.

## Updating

Close LootDrop before manually updating. Keep a separate backup of your collection and use the signed release checksums for the matching release. Portable users should keep their LootDrop-Data folder beside the executable.
