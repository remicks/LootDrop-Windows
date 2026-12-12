#Requires -Version 7.2
# PowerShell 7.2+ supplies standard ZIP SmallestSize compression (.NET 6+).
# Creates fresh version 2 release artifacts. Does not sign or upload them.
# The installer is LootDrop Setup (Setup\LootDrop.Setup.csproj) with the portable ZIP embedded. After building it, the script runs
# its UI test: setup walks every page and installs into a scratch folder with redirected registry keys, then uninstalls.
[CmdletBinding()]
param(
    [ValidateSet('All','Portable','Installer')][string]$Target = 'All'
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
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'packages.Release.lock.json'))) { throw 'Release dependency lock file is required.' }
# One version source: LootDrop.csproj. Asset names must match UpdateService.ValidAsset and announce-release.mjs.
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$') { throw "LootDrop.csproj Version is missing or unsupported: '$version'" }
$setupProject = Join-Path $PSScriptRoot 'Setup\LootDrop.Setup.csproj'
$setupVersion = ([xml](Get-Content -LiteralPath $setupProject -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($setupVersion -ne $version) { throw "LootDrop.csproj ($version) and Setup\LootDrop.Setup.csproj ($setupVersion) versions differ." }
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Setup\packages.Release.lock.json'))) { throw 'Setup release dependency lock file is required.' }
$setupName = "LootDrop-v2-$version-Setup.exe"
$portableName = "LootDrop-v2-$version-Portable-win-x64.zip"
$sumsName = "LootDrop-v2-$version-SHA256SUMS.txt"
$releaseNotes = Join-Path $PSScriptRoot "RELEASE-$version.md"
if (-not (Test-Path -LiteralPath $releaseNotes -PathType Leaf)) { throw "Release notes RELEASE-$version.md are required." }
$run = Join-Path $dist ('v2-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$publish = Join-Path $run 'publish'
New-Item -ItemType Directory -Path $run | Out-Null
# Restore must refresh advisory data; all audit failures and advisories are errors in the project.
& dotnet restore $project -r win-x64 -p:Configuration=Release --locked-mode --force --no-http-cache
if ($LASTEXITCODE -ne 0) { throw 'Locked restore / vulnerability audit failed. No release created.' }
& dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false `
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
$portable = Join-Path $run $portableName
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $portable, [IO.Compression.CompressionLevel]::SmallestSize, $false)
# Only the portable ZIP gets the LootDrop-Data folder that switches on portable data. Setup embeds this ZIP but never installs that folder.
$zip = [IO.Compression.ZipFile]::Open($portable, [IO.Compression.ZipArchiveMode]::Update)
try {
    $entry = $zip.CreateEntry('LootDrop-Data/README.txt', [IO.Compression.CompressionLevel]::SmallestSize)
    $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
    try { $writer.Write("LootDrop keeps this portable copy's collection, settings, backups and reports in this folder.`r`nKeep it next to LootDrop.exe. To use the normal per-user data folder instead, move this folder somewhere else first (it holds your collection).`r`n") }
    finally { $writer.Dispose() }
} finally { $zip.Dispose() }
if ($Target -in @('All','Installer')) {
    # LootDrop Setup: the same audited restore, with the portable ZIP embedded as its payload (setup leaves out LootDrop-Data).
    $setupPublish = Join-Path $run 'setup-publish'
    & dotnet restore $setupProject -r win-x64 -p:Configuration=Release --locked-mode --force --no-http-cache
    if ($LASTEXITCODE -ne 0) { throw 'Setup locked restore / vulnerability audit failed. No installer created.' }
    & dotnet publish $setupProject -c Release -r win-x64 --self-contained true --no-restore `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false "-p:AppZip=$portable" -o $setupPublish
    if ($LASTEXITCODE -ne 0) { throw 'Setup publish failed.' }
    $setupExe = Join-Path $run $setupName
    Copy-Item -LiteralPath (Join-Path $setupPublish 'LootDrop-Setup.exe') -Destination $setupExe
    # UI test: every page, install over a fake Inno install, uninstall, a PNG per page and setup-ui-result.txt. Test registry keys and folders only.
    $uiTest = Join-Path $run 'setup-ui-test'
    $test = Start-Process -FilePath $setupExe -ArgumentList @('--ui-test', ('"' + $uiTest + '"')) -PassThru
    if (-not $test.WaitForExit(180000)) { $test.Kill(); throw 'Setup UI test timed out.' }
    $result = Join-Path $uiTest 'setup-ui-result.txt'
    if (-not (Test-Path -LiteralPath $result)) { throw 'Setup UI test wrote no result.' }
    $resultText = Get-Content -LiteralPath $result -Raw
    if ($test.ExitCode -ne 0 -or -not $resultText.StartsWith('PASS:')) { throw "Setup UI test failed: $resultText" }
    Write-Host $resultText
    $pages = @(Get-ChildItem -LiteralPath $uiTest -Filter 'setup-*.png' -File)
    if ($pages.Count -lt 4) { throw 'Setup UI test saved fewer than four page snapshots.' }
}
Get-ChildItem -LiteralPath $run -File | Where-Object Extension -in @('.exe','.zip') |
    Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $([IO.Path]::GetFileName($_.Path))" } |
    Set-Content -LiteralPath (Join-Path $run $sumsName)
Write-Host "Artifacts: $run"
Write-Host 'Build completed. This is not distribution approval; follow SECURITY-AUDIT.md before sharing.'





