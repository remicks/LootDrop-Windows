# Building LootDrop version 2 packages

**0.7.5:** use PowerShell 7.2+ (`pwsh`). The portable ZIP uses standard SmallestSize compression. The single-file payload is internally uncompressed so the installer compresses better; the extracted EXE is larger. Releases remain self-contained and untrimmed. See RELEASE-0.7.5.md for measurements and recovery/duplicate-handling changes.

Read SECURITY-AUDIT.md first. Requirements: .NET 10 SDK and Windows x64, run from an interactive desktop session (the installer build runs LootDrop Setup's UI test, which opens its window). Obtain tools from their official publishers. The scripts never download/install tools, launch the app, register real startup or Installed apps entries, or upload artifacts.

```powershell
.\Build-Tester-Releases.ps1 -Target Portable
.\Build-Tester-Releases.ps1 -Target All
```

Each invocation creates a fresh `dist\v2-<timestamp>-<random>` folder. It contains the publish folders, the setup UI test's results and a `release` folder with exactly the files a release has: the Setup EXE (`-Target All` or `Installer`), the portable ZIP, the project ZIP (`git archive` of the committed project), the release report (a copy of `RELEASE-<version>.md`), the archive validation note and `SHA256SUMS.txt`, which lists every other file in the folder. Upload all of them; `Sign-Release.ps1` adds the signature. No existing artifacts are deleted or reused. A failed audit/restore/publish/compiler invocation stops the build. Inspect the exit status and logs; a leftover folder is not evidence of success.

Release restore uses `packages.Release.lock.json`, explicit NuGet.org package/audit sources, and audits direct plus transitive dependencies. Audit-data failures and reported vulnerabilities block publishing. Debug builds use a separate lock file and may include development diagnostics; distribute only Release output. Do not bypass advisory errors or regenerate locks without reviewing the dependency changes.

Packages are self-contained, single-file, compressed, without ReadyToRun or aggressive trimming. Native components may extract at runtime. These settings favor smaller packages while retaining Avalonia functionality; size depends on the SDK/runtime. The source ZIP excludes all generated binaries and user data.

Build-Windows.ps1 delegates to the same audited Portable path. Stale-output/SkipPublish paths have been removed.

## LootDrop Setup (0.8.4 and later)

The installer is `Setup\LootDrop.Setup.csproj`, an Avalonia app in LootDrop's own look (it links `Styles\Controls.axaml`, `Styles\Interface.axaml`, `Services\ThemeCatalog.cs`, the Outfit font, the logo and `Services\Installation.cs` from the app rather than copying them). Its version must match `LootDrop.csproj`. The build embeds the fresh portable ZIP with `-p:AppZip=<zip>`; setup never installs the ZIP's `LootDrop-Data` folder, so installed copies keep `%LOCALAPPDATA%\LootDrop`.

The shipped setup has no test switches. After publishing it, the build publishes a test build of the same setup and payload with `-p:SetupTests=true` (into `setup-test-publish`, never released) and runs `LootDrop-Setup.exe --ui-test <run>\setup-ui-test` from it. Setup creates a fake Inno Setup install, walks Welcome → Where and how → Installing → All set, installs into the scratch folder with registry keys redirected to `HKCU\Software\LootDrop-Tests`, checks the files, shortcuts, start with Windows and Installed apps entry, uninstalls, saves `setup-*.png` per page and writes `setup-ui-result.txt`. The build stops unless it starts with `PASS:`. To run it by hand against any portable ZIP, build setup with `-p:SetupTests=true` and run `LootDrop-Setup.exe --ui-test <empty folder> --payload <portable zip>`. The test empties its folder first, so it refuses a folder with files it didn't make.

Setup switches: none (normal pages), `--silent` (install over the existing copy without questions; the in-app updater adds `--relaunch` to reopen LootDrop), `--dir <folder>`. The Inno switches older LootDrop versions pass (`/SILENT`, `/VERYSILENT`, `/RELAUNCH=1`, `/DIR=`) are accepted so 0.8.3 can update to it. Exit codes: 0 installed, 1602 cancelled, 1603 failed.

Installed apps: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\LootDrop` with `InstallLocation`, `DisplayVersion`, `UninstallString` = `"<folder>\LootDrop.exe" --uninstall` and `QuietUninstallString` = `... --uninstall --quiet`. `--uninstall` exits 0 removed, 1602 cancelled, 1603 running or failed, 1605 not installed by setup. Setup removes the old Inno entry (`{ED3AB605-01BD-4EE3-8BDD-5BEE14226B1F}_is1`) and its `unins###` files when it takes over that folder.

Successful build output is not approval to distribute. Check the audit evidence and complete GUI, install/update/uninstall, startup and clean-machine validation in an isolated Windows account/VM before outside testing. Do not disable antivirus or SmartScreen. Signing and independent runtime/native-library checks remain the maintainer's responsibility.


## GitHub and Discord delivery

Release checksums are signed offline. Upload every file to a **draft** release whose tag points at the pushed `main` commit, then run `./Sign-Release.ps1 -Version <version>` on the maintainer's PC. It checks the draft against the commit and the checksum list, signs `LootDrop-v2-<version>-SHA256SUMS.txt` with the key in `%USERPROFILE%\.release-signing`, uploads the `.sig`, and publishes the release (a prerelease stays one), which starts the Discord announcement. Never copy the private key into the repository, GitHub secrets, logs or chat, and never replace it: every 0.8.3 or later copy trusts the public key in `Services/UpdateSignature.cs`.

Every published build, including tester prereleases, must receive a Discord release announcement after all uploads finish, with all mention categories disabled. Follow [the publication policy](DISCORD-RELEASES.md): upload every artifact to a draft, publish last, and verify the announcement workflow reports successful delivery before reporting publication complete. Local package creation alone does not publish or announce a release.
