#Requires -Version 7
<#
Signs LootDrop releases for in-app updates and publishes them.

Build-Tester-Releases.ps1 builds the release files into dist\<run>\release: Setup.exe, the portable ZIP, the project ZIP,
the release report, the archive validation note and SHA256SUMS.txt, which lists all the others. Upload all of them to a
draft release whose tag points at the pushed main commit. This script runs on the maintainer's PC, where the private
signing key lives (never on GitHub). It checks the draft, signs its SHA256SUMS.txt, uploads SHA256SUMS.txt.sig and
publishes the release, which sends the Discord announcement. LootDrop's in-app updater refuses any release whose
checksum list isn't signed with this key, so someone who takes over the GitHub account or the workflow still can't
push an update through the in-app updater.

  ./Sign-Release.ps1 -Version 1.2.3      Sign and publish the draft for that version.
  ./Sign-Release.ps1 -NoPublish          Sign and upload the signature, but leave the release as a draft.
  ./Sign-Release.ps1 -NewKey             Create the signing key (once). Writes a backup to move offline.
  ./Sign-Release.ps1 -Restore <pem>      Load the key from a backup on a new or rebuilt PC.

The key is stored in %USERPROFILE%\.release-signing, encrypted with Windows DPAPI for the current Windows account,
in a folder only that account and SYSTEM can open. Nothing secret is printed or written to this repository.
#>
[CmdletBinding(DefaultParameterSetName = 'Sign')]
param(
    [Parameter(ParameterSetName = 'Sign', Mandatory)][string]$Version,
    [Parameter(ParameterSetName = 'Sign')][switch]$NoPublish,
    [Parameter(ParameterSetName = 'Sign')][ValidateSet('remicks/LootDrop-Windows','Degenerate-Apps/LootDrop-Windows')][string]$ReleaseRepository = 'remicks/LootDrop-Windows',
    [Parameter(ParameterSetName = 'NewKey', Mandatory)][switch]$NewKey,
    [Parameter(ParameterSetName = 'Restore', Mandatory)][string]$Restore
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Security

# --- Per-app settings ---
$Repo = $ReleaseRepository
$SigningNamespace = 'remicks/LootDrop-Windows' # Legacy protocol identifier, not the publication destination.
$KeyName = 'LootDrop-Windows'
$SourceKeyFile = Join-Path $PSScriptRoot 'Services\UpdateSignature.cs'
$Branch = 'main'
# Checksum list name; {version} is replaced with the release version. The signature is this name plus .sig.
$SumsPattern = 'LootDrop-v2-{version}-SHA256SUMS.txt'
# Extra arguments for publishing the signed draft, such as --latest. A draft made as a prerelease stays one.
$PublishArgs = @()
# -------------------------
$KeyFolder = Join-Path $HOME '.release-signing'
$KeyFile = Join-Path $KeyFolder "$KeyName.key"
$BackupFile = Join-Path $KeyFolder "$KeyName-BACKUP-private-key.pem"
$Entropy = [Text.Encoding]::UTF8.GetBytes("$KeyName update signing v1")

# Must match Payload() in the app's UpdateSignature source file.
function Get-Payload([string]$Tag, [byte[]]$Sums) {
    $header = [Text.Encoding]::UTF8.GetBytes("$SigningNamespace update signature v1`n$Tag`n")
    return [byte[]]($header + $Sums)
}

function Get-SourcePublicKey {
    $text = Get-Content -LiteralPath $SourceKeyFile -Raw
    if ($text -notmatch 'PublicKey\s*=\s*"([A-Za-z0-9+/=]+)"') { throw "No public key found in $SourceKeyFile." }
    return $Matches[1]
}

function Protect-KeyFolder {
    New-Item -ItemType Directory -Force -Path $KeyFolder | Out-Null
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    icacls $KeyFolder /inheritance:r /grant:r "*${me}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict the key folder.' }
}

function Save-Key([Security.Cryptography.ECDsa]$Key) {
    Protect-KeyFolder
    $pkcs8 = $Key.ExportPkcs8PrivateKey()
    try { [IO.File]::WriteAllBytes($KeyFile, [Security.Cryptography.ProtectedData]::Protect($pkcs8, $Entropy, 'CurrentUser')) }
    finally { [Array]::Clear($pkcs8, 0, $pkcs8.Length) }
}

function Open-Key {
    if (-not (Test-Path -LiteralPath $KeyFile)) { throw "No signing key at $KeyFile. Create one with -NewKey or load a backup with -Restore." }
    $pkcs8 = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile), $Entropy, 'CurrentUser')
    try { $key = [Security.Cryptography.ECDsa]::Create(); $key.ImportPkcs8PrivateKey($pkcs8, [ref]$null) | Out-Null; return $key }
    finally { [Array]::Clear($pkcs8, 0, $pkcs8.Length) }
}

function Get-PublicKey([Security.Cryptography.ECDsa]$Key) { [Convert]::ToBase64String($Key.ExportSubjectPublicKeyInfo()) }

function Test-Signature([string]$PublicKey, [string]$Tag, [byte[]]$Sums, [string]$Signature) {
    $verifier = [Security.Cryptography.ECDsa]::Create()
    try {
        $verifier.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($PublicKey), [ref]$null) | Out-Null
        return $verifier.VerifyData((Get-Payload $Tag $Sums), [Convert]::FromBase64String($Signature.Trim()), 'SHA256', 'IeeeP1363FixedFieldConcatenation')
    } finally { $verifier.Dispose() }
}

if ($NewKey) {
    if (Test-Path -LiteralPath $KeyFile) { throw "A signing key already exists at $KeyFile. Replacing it would stop in-app updates for every installed copy, so this script won't do it." }
    $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
    try {
        Save-Key $key
        [IO.File]::WriteAllText($BackupFile, $key.ExportPkcs8PrivateKeyPem() + "`n")
        Write-Output "Signing key saved (DPAPI, this Windows account only): $KeyFile"
        Write-Output "Backup to move offline, then delete from this PC: $BackupFile"
        Write-Output "Public key for ${SourceKeyFile}: $(Get-PublicKey $key)"
    } finally { $key.Dispose() }
    return
}

if ($Restore) {
    if (Test-Path -LiteralPath $KeyFile) { throw "A signing key already exists at $KeyFile." }
    $key = [Security.Cryptography.ECDsa]::Create()
    try {
        $key.ImportFromPem((Get-Content -LiteralPath $Restore -Raw))
        if ((Get-PublicKey $key) -ne (Get-SourcePublicKey)) { throw 'This backup does not match the public key built into the app. Nothing was saved.' }
        Save-Key $key
        Write-Output "Signing key restored to $KeyFile. You can move the backup offline again."
    } finally { $key.Dispose() }
    return
}

# --- Sign and publish a draft release ---
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Unsupported version '$Version'." }
$tag = "v$Version"
$SumsName = $SumsPattern.Replace('{version}', $Version)
$SigName = "$SumsName.sig"

Push-Location $PSScriptRoot
try {
    git fetch -q origin $Branch; if ($LASTEXITCODE -ne 0) { throw 'git fetch failed.' }
    $head = (git rev-parse HEAD).Trim(); $remote = (git rev-parse "origin/$Branch").Trim()
    if (git status --porcelain --untracked-files=no) { throw "The working tree has uncommitted changes. Sign only from a clean checkout of $Branch." }
    if ($head -ne $remote) { throw "This checkout ($head) isn't origin/$Branch ($remote)." }
} finally { Pop-Location }

$release = gh release view $tag --repo $Repo --json isDraft,tagName,targetCommitish,assets | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or -not $release) { throw "No release $tag found. Upload the files from Build-Tester-Releases.ps1's release folder to a draft release first." }
if (-not $release.isDraft) { throw "$tag is already published. Signatures are added only to drafts." }
# A draft made with --target <commit> records the commit; one made from a branch name or tag records that, so use the tag's commit then.
$built = $release.targetCommitish
if ($built -notmatch '^[0-9a-f]{40}$') {
    git -C $PSScriptRoot fetch -q origin "refs/tags/${tag}:refs/tags/${tag}" 2>$null
    $built = (git -C $PSScriptRoot rev-parse -q --verify "refs/tags/$tag^{commit}" 2>$null)
    if (-not $built) { throw "The draft names '$($release.targetCommitish)' and there's no $tag tag to check it against. Nothing was signed." }
    $built = $built.Trim()
}
if ($built -ne $head) { throw "The draft was built from $built, not this checkout ($head). Nothing was signed." }
$assetNames = @($release.assets | ForEach-Object name)
if ($assetNames -contains $SigName) { throw "$tag already has a signature. Delete it by hand only if you're sure it's wrong." }
if ($assetNames -notcontains $SumsName) { throw "$tag has no $SumsName." }

$work = Join-Path ([IO.Path]::GetTempPath()) ("lootdrop-sign-" + [Guid]::NewGuid().ToString('n'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    gh release download $tag --repo $Repo --dir $work; if ($LASTEXITCODE -ne 0) { throw 'Downloading the draft files failed.' }
    $sumsBytes = [IO.File]::ReadAllBytes((Join-Path $work $SumsName))
    $listed = @{}
    foreach ($line in ([Text.Encoding]::UTF8.GetString($sumsBytes) -split "`n")) {
        $line = $line.Trim(); if (-not $line) { continue }
        if ($line -notmatch '^([0-9a-f]{64})\s+\*?([^\\/:"]+)$') { throw "Unexpected checksum line: $line" }
        $listed[$Matches[2]] = $Matches[1]
    }
    $others = @($assetNames | Where-Object { $_ -ne $SumsName })
    $missing = @($others | Where-Object { -not $listed.ContainsKey($_) }) + @($listed.Keys | Where-Object { $others -notcontains $_ })
    if ($missing) { throw "The checksum list and the draft's files don't match: $($missing -join ', ')" }
    foreach ($name in $others) {
        $actual = (Get-FileHash -LiteralPath (Join-Path $work $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $listed[$name]) { throw "$name doesn't match its checksum." }
    }
    $profile = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'LootDrop.csproj') -Raw)).Project.PropertyGroup.LootDropReleaseFeed
    if (@($profile).Count -ne 1 -or $profile -cnotin @('Legacy','Bridge','Organization')) { throw 'No valid committed updater profile.' }
    $expectedRepo = if ($profile -ceq 'Organization') { 'Degenerate-Apps/LootDrop-Windows' } else { 'remicks/LootDrop-Windows' }
    if ($Repo -cne $expectedRepo) { throw 'Draft destination does not match the committed updater profile.' }
    $validation = Join-Path $work "LootDrop-v2-$Version-Archive-Validation.txt"
    if (-not (Test-Path -LiteralPath $validation -PathType Leaf)) { throw 'Missing package validation report.' }
    $lines = @(Get-Content -LiteralPath $validation)
    $rehearsalMode = if ($profile -ceq 'Organization') { 'regular install-over' } else { 'quiet update' }
    if (@($lines | Where-Object { $_ -clike 'PASS: packaged update feed:*' }).Count -ne 1 -or
        $lines -cnotcontains "PASS: packaged update feed: $profile." -or
        -not ($lines | Where-Object { $_ -clike "PASS: production packaged Setup 1.0.4 -> $Version ${rehearsalMode}:*" })) {
        throw 'The package report does not prove the expected feed and Windows install-over rehearsal.'
    }
    Write-Output "Checked $($others.Count) files in the $tag draft against $SumsName (built from $built)."

    $key = Open-Key
    try {
        $publicKey = Get-SourcePublicKey
        if ((Get-PublicKey $key) -ne $publicKey) { throw 'The signing key on this PC does not match the public key built into the app.' }
        $signature = [Convert]::ToBase64String($key.SignData((Get-Payload $tag $sumsBytes), 'SHA256', 'IeeeP1363FixedFieldConcatenation'))
    } finally { $key.Dispose() }
    if (-not (Test-Signature $publicKey $tag $sumsBytes $signature)) { throw 'The new signature did not verify. Nothing was uploaded.' }
    $sigFile = Join-Path $work $SigName
    [IO.File]::WriteAllText($sigFile, $signature + "`n", [Text.Encoding]::ASCII)
    gh release upload $tag $sigFile --repo $Repo; if ($LASTEXITCODE -ne 0) { throw 'Uploading the signature failed.' }
    Write-Output "Signed $SumsName for $tag and uploaded $SigName."
} finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }

if ($NoPublish) { Write-Output "$tag is signed and stays a draft. Publish it with: gh release edit $tag --repo $Repo --draft=false $($PublishArgs -join ' ')"; return }
gh release edit $tag --repo $Repo --draft=false @PublishArgs; if ($LASTEXITCODE -ne 0) { throw 'Publishing failed. The signed draft is unchanged.' }

# Check what everyone now downloads, without GitHub credentials.
$base = "https://github.com/$Repo/releases/download/$tag"
$publicSums = (Invoke-WebRequest -Uri "$base/$SumsName" -UseBasicParsing -MaximumRedirection 5).Content
if ($publicSums -is [string]) { $publicSums = [Text.Encoding]::UTF8.GetBytes($publicSums) }
$publicSig = (Invoke-WebRequest -Uri "$base/$SigName" -UseBasicParsing -MaximumRedirection 5).Content
if ($publicSig -is [byte[]]) { $publicSig = [Text.Encoding]::ASCII.GetString($publicSig) }
if (-not (Test-Signature (Get-SourcePublicKey) $tag ([byte[]]$publicSums) $publicSig)) { throw "Published $tag, but its public signature did not verify. Check the release now." }
Write-Output "Published $tag. The public signature verifies; the Discord announcement workflow starts on publish."
