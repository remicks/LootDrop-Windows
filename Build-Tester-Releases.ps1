#Requires -Version 7.2
# PowerShell 7.2+ supplies standard ZIP SmallestSize compression (.NET 6+).
# Creates fresh version 2 release artifacts. Does not sign or upload them.
# The installer is LootDrop Setup (Setup\LootDrop.Setup.csproj) with the portable ZIP embedded. After building it, the script runs
# its UI test in a separate test build of setup (-p:SetupTests=true; the shipped setup has no test switches): setup walks every
# page and installs into a scratch folder with redirected registry keys, then uninstalls.
# The run's release\ folder holds exactly the files a release has, which announce-release.mjs requires and Sign-Release.ps1
# checks against the checksum list: Setup.exe, the portable ZIP, the project ZIP, the release report, the archive validation
# note and SHA256SUMS.txt (which lists every other file). Sign-Release.ps1 adds SHA256SUMS.txt.sig.
[CmdletBinding()]
param(
    [ValidateSet('All','Portable','Installer')][string]$Target = 'All',
    [ValidateSet('Legacy','Bridge','Organization')][string]$UpdateFeed
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location -LiteralPath $PSScriptRoot
$project = Join-Path $PSScriptRoot 'LootDrop.csproj'
$dist = Join-Path $PSScriptRoot 'dist'
# Avoid following a pre-existing junction into an unrelated project or user-data folder.
foreach ($folder in @($PSScriptRoot,$dist)) {
    if ((Test-Path -LiteralPath $folder) -and ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Linked build folders are not supported: $folder"
    }
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDK required.' }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw 'git is required to archive the committed project.' }
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'packages.Release.lock.json'))) { throw 'Release dependency lock file is required.' }
# One version source: LootDrop.csproj. Asset names must match UpdateService.ValidAsset and announce-release.mjs.
$appProperties = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup
$version = $appProperties.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $UpdateFeed) { $UpdateFeed = $appProperties.LootDropReleaseFeed }
if ($UpdateFeed -cnotin @('Legacy','Bridge','Organization')) { throw 'A valid packaged update feed is required.' }
if ($version -notmatch '^[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$') { throw "LootDrop.csproj Version is missing or unsupported: '$version'" }
$setupProject = Join-Path $PSScriptRoot 'Setup\LootDrop.Setup.csproj'
$setupVersion = ([xml](Get-Content -LiteralPath $setupProject -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($setupVersion -ne $version) { throw "LootDrop.csproj ($version) and Setup\LootDrop.Setup.csproj ($setupVersion) versions differ." }
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Setup\packages.Release.lock.json'))) { throw 'Setup release dependency lock file is required.' }
# Release file names: UpdateService.ValidAsset accepts the first two; announce-release.mjs requires all of them plus the .sig.
$setupName = "LootDrop-v2-$version-Setup.exe"
$portableName = "LootDrop-v2-$version-Portable-win-x64.zip"
$projectName = "LootDrop-v2-Windows-$version-Project.zip"
$reportName = "LootDrop-v2-$version-Release-Report.md"
$validationName = "LootDrop-v2-$version-Archive-Validation.txt"
$sumsName = "LootDrop-v2-$version-SHA256SUMS.txt"
$releaseNotes = Join-Path $PSScriptRoot "RELEASE-$version.md"
if (-not (Test-Path -LiteralPath $releaseNotes -PathType Leaf)) { throw "Release notes RELEASE-$version.md are required." }
$run = Join-Path $dist ('v2-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$publish = Join-Path $run 'publish'
$release = Join-Path $run 'release'
New-Item -ItemType Directory -Path $run | Out-Null
New-Item -ItemType Directory -Path $release | Out-Null
$validation = [Collections.Generic.List[string]]::new()
# Restore must refresh advisory data; all audit failures and advisories are errors in the project.
& dotnet restore $project -r win-x64 -p:Configuration=Release --locked-mode --force --no-http-cache
if ($LASTEXITCODE -ne 0) { throw 'Locked restore / vulnerability audit failed. No release created.' }
& dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore `
    "-p:LootDropUpdateFeed=$UpdateFeed" -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false `
    -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
if (-not (Test-Path -LiteralPath (Join-Path $publish 'LootDrop.exe'))) { throw 'Published executable missing.' }
# Native dependency packages can copy over 100 MiB of developer symbols despite DebugSymbols=false.
# They are not runtime inputs. Remove only symbol files in this newly created publish directory.
foreach ($symbols in Get-ChildItem -LiteralPath $publish -Filter '*.pdb' -File) {
    Remove-Item -LiteralPath $symbols.FullName -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SECURITY-AUDIT.md') -Destination $run
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SECURITY-RECHECK-2026-11-18.md') -Destination $run
Copy-Item -LiteralPath $releaseNotes -Destination $run
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SECURITY-THEMES-FONTS-0.7.14.md') -Destination $run
# The installer embeds the portable ZIP, so it is always built.
$portable = Join-Path $release $portableName
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $portable, [IO.Compression.CompressionLevel]::SmallestSize, $false)
# Only the portable ZIP gets the LootDrop-Data folder that switches on portable data. Setup embeds this ZIP but never installs that folder.
$zip = [IO.Compression.ZipFile]::Open($portable, [IO.Compression.ZipArchiveMode]::Update)
try {
    $entry = $zip.CreateEntry('LootDrop-Data/README.txt', [IO.Compression.CompressionLevel]::SmallestSize)
    $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
    try { $writer.Write("LootDrop keeps this portable copy's collection, settings, backups and reports in this folder.`r`nKeep it next to LootDrop.exe. To use the normal per-user data folder instead, move this folder somewhere else first (it holds your collection).`r`n") }
    finally { $writer.Dispose() }
} finally { $zip.Dispose() }
$appVersion = (Get-Item -LiteralPath (Join-Path $publish 'LootDrop.exe')).VersionInfo.FileVersion
if ($appVersion -ne "$version.0") { throw "Published LootDrop.exe is version '$appVersion', not $version." }
$validation.Add("PASS: app version $appVersion.")
$feedExit = @{ Legacy = 40; Bridge = 41; Organization = 42 }[$UpdateFeed]
$probe = Start-Process -FilePath (Join-Path $publish 'LootDrop.exe') -ArgumentList '--report-update-feed' -PassThru -NoNewWindow
try {
    if (-not $probe.WaitForExit(20000)) { $probe.Kill($true); throw 'Packaged update feed diagnostic timed out.' }
    if ($probe.ExitCode -ne $feedExit) { throw "Packaged update feed does not match $UpdateFeed (got exit $($probe.ExitCode))." }
} finally { $probe.Dispose() }
$validation.Add("PASS: packaged update feed: $UpdateFeed.")
$zip = [IO.Compression.ZipFile]::OpenRead($portable)
try {
    $names = @($zip.Entries | ForEach-Object FullName)
    $exeEntry = $zip.GetEntry('LootDrop.exe')
    if (-not $exeEntry) { throw 'The portable ZIP has no LootDrop.exe.' }
    $sha = [Security.Cryptography.SHA256]::Create()
    $entryStream = $exeEntry.Open()
    try { $zipped = [Convert]::ToHexString($sha.ComputeHash($entryStream)) } finally { $entryStream.Dispose(); $sha.Dispose() }
} finally { $zip.Dispose() }
if ($zipped -ne (Get-FileHash -LiteralPath (Join-Path $publish 'LootDrop.exe') -Algorithm SHA256).Hash) { throw "The portable ZIP's LootDrop.exe doesn't match the published one." }
$validation.Add("PASS: the portable ZIP's LootDrop.exe matches the published runtime by SHA-256; the ZIP has $($names.Count) entries, including LootDrop-Data/README.txt.")
if ($Target -in @('All','Installer')) {
    # LootDrop Setup: the same audited restore, with the portable ZIP embedded as its payload (setup leaves out LootDrop-Data).
    $setupPublish = Join-Path $run 'setup-publish'
    & dotnet restore $setupProject -r win-x64 -p:Configuration=Release --locked-mode --force --no-http-cache
    if ($LASTEXITCODE -ne 0) { throw 'Setup locked restore / vulnerability audit failed. No installer created.' }
    & dotnet publish $setupProject -c Release -r win-x64 --self-contained true --no-restore `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false "-p:AppZip=$portable" -o $setupPublish
    if ($LASTEXITCODE -ne 0) { throw 'Setup publish failed.' }
    $setupExe = Join-Path $release $setupName
    Copy-Item -LiteralPath (Join-Path $setupPublish 'LootDrop-Setup.exe') -Destination $setupExe
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $quietResult = & (Join-Path $PSScriptRoot '.github/scripts/test-quiet-update-release.ps1') -Setup $setupExe -ExpectedApp (Join-Path $publish 'LootDrop.exe') -NewVersion $version -ExpectedFeedExit $feedExit
        if (-not ($quietResult -is [string] -and $quietResult.StartsWith('PASS: production packaged Setup'))) { throw 'Quiet update fixture produced no PASS result.' }
        Write-Host $quietResult
        $validation.Add($quietResult)
    }
    # The shipped setup has no --ui-test or --payload. A test build of the same setup and payload (-p:SetupTests=true) runs the UI test
    # and is never released.
    $setupTestPublish = Join-Path $run 'setup-test-publish'
    & dotnet publish $setupProject -c Release -r win-x64 --self-contained true --no-restore `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false -p:SetupTests=true "-p:AppZip=$portable" -o $setupTestPublish
    if ($LASTEXITCODE -ne 0) { throw 'Setup test build failed.' }
    # UI test: every page, install over a fake Inno install, uninstall, a PNG per page and setup-ui-result.txt. Test registry keys and folders only.
    $uiTest = Join-Path $run 'setup-ui-test'
    $test = Start-Process -FilePath (Join-Path $setupTestPublish 'LootDrop-Setup.exe') -ArgumentList @('--ui-test', ('"' + $uiTest + '"')) -PassThru
    if (-not $test.WaitForExit(180000)) { $test.Kill(); throw 'Setup UI test timed out.' }
    $result = Join-Path $uiTest 'setup-ui-result.txt'
    if (-not (Test-Path -LiteralPath $result)) { throw 'Setup UI test wrote no result.' }
    $resultText = Get-Content -LiteralPath $result -Raw
    if ($test.ExitCode -ne 0 -or -not $resultText.StartsWith('PASS:')) { throw "Setup UI test failed: $resultText" }
    Write-Host $resultText
    $pages = @(Get-ChildItem -LiteralPath $uiTest -Filter 'setup-*.png' -File)
    if ($pages.Count -lt 4) { throw 'Setup UI test saved fewer than four page snapshots.' }
    $validation.Add("PASS: setup UI test (test build of the same setup and payload): $(($resultText -split "`r?`n")[0])")
}
# The committed project, as the source ZIP every release carries.
$commit = (git -C $PSScriptRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'git rev-parse failed.' }
& git -C $PSScriptRoot archive --format=zip -o (Join-Path $release $projectName) HEAD
if ($LASTEXITCODE -ne 0) { throw 'git archive failed.' }
$dirty = git -C $PSScriptRoot status --porcelain --untracked-files=no
$validation.Insert(0, "LootDrop Windows v2 $version archive validation, $(Get-Date -Format 'MMMM d, yyyy')")
$source = if ($dirty) { "WARN: the working tree had uncommitted changes, so the programs may not match the project ZIP ($commit)." } else { "PASS: the project ZIP is the committed Windows project ($commit), which the programs were built from." }
$validation.Insert(1, $source)
$validation.Add("PASS: release file names match the in-app updater's accepted LootDrop-v2-$version-* names and announce-release.mjs.")
$validation.Add("Not signed yet: Sign-Release.ps1 checks the draft against $sumsName, signs it and uploads $sumsName.sig.")
Copy-Item -LiteralPath $releaseNotes -Destination (Join-Path $release $reportName)
[IO.File]::WriteAllText((Join-Path $release $validationName), (($validation -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
# Every release file is listed (lower-case hex, LF), as Sign-Release.ps1 and the in-app updater expect.
$sums = Get-ChildItem -LiteralPath $release -File | Where-Object Name -ne $sumsName | Sort-Object Name |
    ForEach-Object { "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
[IO.File]::WriteAllText((Join-Path $release $sumsName), (($sums -join "`n") + "`n"), [Text.Encoding]::ASCII)
Write-Host "Artifacts: $run"
Write-Host "Release files (upload all of them to the draft): $release"
Write-Host 'Build completed. This is not distribution approval; follow SECURITY-AUDIT.md before sharing.'





