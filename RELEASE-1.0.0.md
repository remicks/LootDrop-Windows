# LootDrop Windows 1.0.0

The first stable Windows release on the existing LootDrop v2 codebase. The signed update lane and package names stay compatible with existing Tester installations.

## Discord summary

- Fresh installations default to the per-user Degenerate Apps folder. Existing copies update in place, and your collection, cache and preferences are not moved.
- The Start menu groups LootDrop under Degenerate Apps. Setup migrates only its own legacy shortcut and leaves other apps and unrelated shortcuts alone.
- Both Stable-only and Tester-inclusive settings can receive this stable update. Portable copies stay portable.

## Update and recovery

- No administrator rights or Program Files migration. The new program default is %LOCALAPPDATA%\Degenerate Apps\LootDrop. The installed data directory remains %LOCALAPPDATA%\LootDrop.
- Existing installed folders and the current update-channel preference are preserved. A pre-existing unrelated Start menu shortcut is never overwritten, and a legacy link is retained if it cannot safely move.
- Existing in-app checksum signature verification remains required. Windows executables remain unsigned (Windows may show Unknown publisher).
