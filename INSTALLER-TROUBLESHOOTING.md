# Installer troubleshooting — version 2 security update

Use Build-Tester-Releases.ps1, which creates fresh audited output. `-SkipPublish` is intentionally unsupported. Since 0.8.4 the installer is LootDrop Setup (`Setup\LootDrop.Setup.csproj`); Inno Setup is no longer needed.

If the setup UI test fails, read `setup-ui-test\setup-ui-result.txt` and the `setup-*.png` page pictures in the run folder. The test needs an interactive desktop session because setup opens its window. It only touches `HKCU\Software\LootDrop-Tests` and the scratch folder; if it was interrupted, that key can be deleted safely.

If a user's install says LootDrop is running, they should choose Exit LootDrop from the tray menu and press Try again. A quiet in-app update waits up to a minute for LootDrop to close, then exits with 1603 and changes nothing.

If NuGet audit data is unavailable or a package advisory is reported, the build stops before publishing. Restore connectivity or investigate/update the dependency; do not suppress the warning to obtain a release. If a lock mismatch occurs after an intentional package update, review and regenerate the Release lock, then repeat the security checks.

If the build fails, keep the full log. A portable ZIP or installer from an earlier folder is not a substitute for a successful current build. Output folders are unique and are never automatically cleaned up.

See SECURITY-AUDIT.md and BUILD-FOR-TESTERS.md for current commands and manual validation requirements.
