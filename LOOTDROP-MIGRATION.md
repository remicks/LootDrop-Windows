# LootDrop Windows repository handoff
Baseline: public v1.0.4, commit d41319173427b89aa1235a72527012278e576142.

The app keeps its install identity, AppData, and production signing key.
Builds explicitly select a release feed profile via the MSBuild property
`LootDropUpdateFeed`:

- `Legacy` (the default while preparing): normal signed updates from the incumbent repo.
- `Bridge` (the last release published in the incumbent repo): checks the new org
  stable feed only. A newer release must have a valid signed checksum list and the exact
  same package hash GitHub advertises. Settings then opens the verified package's
  exact URL in the browser, never the native download/install path.
- `Organization` (the first org release and later): the normal updater reads the
  org directly, with existing update channels and signature/package verification.

No cross-feed release URLs, arbitrary API redirects, or key rotation are required.
The signing payload namespace is intentionally unchanged so historical signatures remain valid.
The signer publication destination is selected separately.

Before transferring:
1. Test both build profiles and rehearse real install-in-place from signed v1.0.4 in a
   disposable Windows environment with sample settings, library/wishlist, and an
   unrelated peer file. Verify failed update rollback and direct browser download.
   Test with an inert test signer only for fixtures; never use the production key there.
2. Publish the signed Bridge build first on the incumbent feed. On cutover, publish the
   next version using Organization mode and confirm the Bridge button downloads its
   exact installer. Anyone who skipped the bridge can use that same Setup manually.
3. Check organization Actions permissions, secret availability, the Discord
   notification owner guard, and DegenHub's catalog separately. Do not update
   DegenHub before the child app migrations have passed.
4. Check the real package signature and hash from the new home. Keep the in-place
   upgrade as the default; use clean install only if needed and backup/restore passed.

Run the source and headless Settings fixtures:
`dotnet run --project SecurityChecks/SecurityChecks.csproj -c Release -- --repository-move`
