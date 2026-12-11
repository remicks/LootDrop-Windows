# LootDrop Windows v2 0.8.3 — one-step signed updates

This tester prerelease makes updating LootDrop as easy as RustyLlama, and makes in-app updates safer: every release's checksum list is now signed with a key kept offline. Your collection, themes and settings carry over from 0.8.2.

## Discord summary

- Install update now downloads, checks and installs the new version in one step, then restarts LootDrop with your collection.
- Portable copies update themselves too, and keep the old LootDrop.exe as LootDrop.exe.previous.
- LootDrop checks for updates about once a day and shows an Update button when one is out.
- Updates are signed: LootDrop only installs a release whose checksum list is signed with the LootDrop release key.

## Easier updates

- **Install update:** downloads the update, checks its signature and SHA-256, installs it and reopens LootDrop. Installed copies run the installer; portable copies replace LootDrop.exe in their own folder and keep the old one as LootDrop.exe.previous. The LootDrop-Data folder is never touched.
- **Update button:** when an update is found, an Update button appears at the bottom of the navigation, and the tray menu reads Install update. If LootDrop is in the tray, a notice says an update is out.
- **Daily check:** LootDrop checks GitHub for a new release about once a day while it's open. Turn this off in Settings > Updates.
- **After the restart:** LootDrop says which version it updated from and to. If the update didn't take, it says so instead.

## Signed updates

- Each release now has `LootDrop-v2-<version>-SHA256SUMS.txt.sig`, a signature of its checksum list made with a key that is kept offline on the maintainer's PC and never uploaded to GitHub.
- Install update and Download package check that signature before downloading anything. A release without a valid signature is still shown, but LootDrop says it isn't signed and sends you to the release page instead.
- 0.8.2 can't check signatures yet, so the first update that is checked this way is 0.8.3 to the next version.
- LootDrop is still not code-signed, so Windows may show "Unknown publisher". [CODE-SIGNING-POLICY.md](CODE-SIGNING-POLICY.md) explains how to check a download yourself.

## Validation and status

912 offline security/reliability/UI checks passed, including 37 new checks: one-step install for installed and portable copies, the daily check, the Update button and "Updated from" message, and signed checksum lists (unsigned releases, another key, a changed list, another release's signature, a list that disagrees with GitHub, and the real key). 27 announcement tests and 66 published resource checks passed, and the portable ZIP holds the published LootDrop.exe and LootDrop-Data/README.txt only.

Not validated: a real in-app update from 0.8.3 to a later version (0.8.2 can't check signatures, so the first real signed update will be 0.8.3 to the next release), launching this build on a clean PC, and portable self-update in a read-only or network folder.
