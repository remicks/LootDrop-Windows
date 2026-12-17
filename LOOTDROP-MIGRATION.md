# LootDrop Windows migration rehearsal
Baseline: public v1.0.4, commit d41319173427b89aa1235a72527012278e576142.

This candidate leaves the installed app, AppData, and update signing key unchanged.
The pre-transfer feed is unchanged. Only a permanent redirect from the exact legacy
GitHub API endpoint enables a request to the exact Degenerate Apps endpoint. The
redirect Location is never followed. Release page and package/checksum/signature URLs
must all match the feed that supplied the release. The signing payload namespace
remains legacy so transferred, historical releases retain their existing signatures.

Before transferring:
1. Verify a signed bridge installer served by the existing repo upgrades the current
   production install on disposable Windows. Seed settings, wishlist/library and an
   unrelated peer file, capture their hashes, then verify preservation after the
   upgrade and after a failed update. Do not sign fixture payloads with the real key.
2. Publish the signed bridge on the existing feed before transfer. Test its next
   update from staged organization metadata, and document that users who miss the
   bridge can use the official new Setup over their old installation. Verify this
   fallback and backup/restore before suggesting uninstall.
3. Check organization Actions permissions, secret availability, the Discord
   notification script's owner guard, and DegenHub's catalog separately. Do not
   change DegenHub or any other repository as part of this pilot.
4. At cutover verify the old API actually returns a permanent redirect, stable release
   metadata uses canonical organization paths, and signatures and package digests
   still verify. If not, pause rollout; do not loosen validation to make it pass.

Run source fixtures with:
`dotnet run --project SecurityChecks/SecurityChecks.csproj -c Release -- --repository-move`
