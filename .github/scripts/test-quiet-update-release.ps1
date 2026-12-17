#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$ExpectedApp,
      [Parameter(Mandatory)][string]$NewVersion, [Parameter(Mandatory)][ValidateSet(40,41,42)][int]$ExpectedFeedExit)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -cnotin @('remicks/LootDrop-Windows','Degenerate-Apps/LootDrop-Windows') -or -not $env:RUNNER_TEMP) {
    throw 'This disposable fixture requires a GitHub-hosted Windows runner in the LootDrop repository.'
}
$registration = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LootDrop'
$oldRegistration = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{ED3AB605-01BD-4EE3-8BDD-5BEE14226B1F}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Read-StartupValue {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run', $false)
    if ($null -eq $key) { return $null }
    try { $key.GetValue('LootDrop', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) }
    finally { $key.Dispose() }
}
$oldVersion = '1.0.4'
$oldName = "LootDrop-v2-$oldVersion-Setup.exe"
$oldSha = 'A1C56B40611D03A0BA723FDA0D7BC4A63ADDC446637F658E5593CB5569E5A6C3'
$root = Join-Path $env:RUNNER_TEMP ('lootdrop-quiet-release-' + [Guid]::NewGuid().ToString('N'))
$target = Join-Path $root 'Installed LootDrop'
$data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'LootDrop'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'Degenerate Apps\LootDrop.lnk'
$legacyStart = Join-Path ([Environment]::GetFolderPath('Programs')) 'LootDrop.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'LootDrop.lnk'
$unexpected = @($registration,$oldRegistration,$data,$start,$legacyStart,$desktop)
if (@($unexpected | Where-Object { Test-Path -LiteralPath $_ }).Count -ne 0 -or
    $null -ne (Read-StartupValue) -or
    @(Get-Process LootDrop -ErrorAction SilentlyContinue).Count -ne 0) { throw 'Refusing a runner with preexisting LootDrop state.' }
[void](New-Item -ItemType Directory -Path $root)
$oldSetup = Join-Path $root $oldName
Invoke-WebRequest -Uri "https://github.com/remicks/LootDrop-Windows/releases/download/v$oldVersion/$oldName" -OutFile $oldSetup -TimeoutSec 90
if ((Get-FileHash -LiteralPath $oldSetup -Algorithm SHA256).Hash -cne $oldSha) { throw 'Pinned fixture setup SHA-256 mismatch.' }
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class QuietFixtureWindow {
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    public static uint ForegroundPid() {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint id);
        return id;
    }
}
"@
function Invoke-Setup([string]$File, [string[]]$Arguments, [int]$Exit, [bool]$Monitor) {
    $info = [Diagnostics.ProcessStartInfo]::new($File)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    foreach ($arg in $Arguments) { $info.ArgumentList.Add($arg) }
    $p = [Diagnostics.Process]::Start($info)
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(110)
        while (-not $p.HasExited) {
            if ([DateTime]::UtcNow -gt $deadline) { $p.Kill($true); throw 'Setup timed out.' }
            if ($Monitor) {
                $p.Refresh()
                if ($p.MainWindowHandle -ne [IntPtr]::Zero -or [QuietFixtureWindow]::ForegroundPid() -eq $p.Id) { $p.Kill($true); throw 'Quiet Setup created an observable main window.' }
            }
            Start-Sleep -Milliseconds 15
        }
        if ($p.ExitCode -ne $Exit) { throw "Expected exit $Exit; received $($p.ExitCode) for: $($Arguments -join ' ')" }
        if (@(Get-Process LootDrop -ErrorAction SilentlyContinue).Count -ne 0) { throw 'Setup unexpectedly launched LootDrop.' }
    }
    finally { $p.Dispose() }
}
function Hash([string]$file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
function VersionOf([string]$file) { (Get-Item -LiteralPath $file).VersionInfo.FileVersion }
function RegistrySnapshot {
    $key = Get-Item -LiteralPath $registration
    $pairs = [ordered]@{}
    foreach ($name in ($key.GetValueNames() | Sort-Object)) {
        if ($name -ne 'DisplayVersion') { $pairs[$name] = $key.GetValue($name) }
    }
    $pairs | ConvertTo-Json -Compress
}
function ExactQuiet([string]$dir, [string]$ver) {
    @('--quiet-update-only','--expected-install-dir',$dir,'--expected-installed-version',$ver)
}
$missing = Join-Path $root 'missing'
Invoke-Setup $Setup (ExactQuiet $missing $oldVersion) 1603 $true
if ((Test-Path -LiteralPath $missing) -or (Test-Path -LiteralPath $registration) -or $null -ne (Read-StartupValue)) { throw 'Quiet setup created missing install/registration/startup.' }
Invoke-Setup $oldSetup @('--silent','--dir',$target) 0 $false
$exe = Join-Path $target 'LootDrop.exe'
$manifest = Join-Path $target '.lootdrop-files.json'
if ((VersionOf $exe) -ne "$oldVersion.0" -or (Get-ItemPropertyValue -LiteralPath $registration -Name DisplayVersion) -ne $oldVersion -or
    (Get-ItemPropertyValue -LiteralPath $registration -Name InstallLocation) -ne $target) { throw 'Old setup did not create the exact registered fixture.' }
$oldHash = Hash $exe
$expectedHash = Hash $ExpectedApp
if ((VersionOf $ExpectedApp) -ne "$NewVersion.0" -or $expectedHash -eq $oldHash) { throw 'Wrong packaged app fixture.' }
[void](New-Item -ItemType Directory -Path $data)
$settings = Join-Path $data 'library.json'
Set-Content -LiteralPath $settings -Value '{"fixture":"preserve settings"}' -NoNewline
$cache = Join-Path $data 'Cache'
[void](New-Item -ItemType Directory -Path $cache)
$cached = Join-Path $cache 'fixture.json'
Set-Content -LiteralPath $cached -Value '{"fixture":"preserve cache"}' -NoNewline
$sibling = Join-Path $root 'unrelated-user-file.txt'
Set-Content -LiteralPath $sibling -Value 'Leave untouched' -NoNewline
$startup = '"' + $exe + '" --tray'
if (-not (Test-Path -LiteralPath $runKey)) { [void](New-Item -Path $runKey -Force) }
Set-ItemProperty -LiteralPath $runKey -Name LootDrop -Value $startup
if ((Read-StartupValue) -cne $startup) { throw 'Startup fixture was not established.' }
$preserved = @{}
foreach ($file in @($manifest,$start,$desktop,$settings,$cached,$sibling)) { $preserved[$file] = Hash $file }
if ($ExpectedFeedExit -eq 42) {
    # Exercise the regular installer path (the same InstallAsync as the UI), not --quiet-update-only.
    # Omit --dir: an existing user's registered location must be selected automatically.
    foreach ($mutable in @($manifest,$start,$desktop)) { $preserved.Remove($mutable) }
    Invoke-Setup $Setup @('--silent') 0 $false
    if ((Hash $exe) -cne $expectedHash -or (VersionOf $exe) -cne "$NewVersion.0" -or
        (Get-ItemPropertyValue -LiteralPath $registration -Name DisplayVersion) -cne $NewVersion -or
        (Get-ItemPropertyValue -LiteralPath $registration -Name InstallLocation) -cne $target -or
        (Read-StartupValue) -cne $startup -or (Test-Path -LiteralPath $oldRegistration) -or
        -not (Test-Path -LiteralPath $start -PathType Leaf) -or -not (Test-Path -LiteralPath $desktop -PathType Leaf)) {
        throw 'Regular install-over did not preserve install identity, startup or shortcuts.'
    }
} else {
    $registryBefore = RegistrySnapshot
    $uninstallNames = @((Get-ChildItem -LiteralPath (Split-Path -Parent $registration)).PSChildName | Sort-Object) -join "|"
    Invoke-Setup $Setup (ExactQuiet $target '1.0.1') 1603 $true
    Invoke-Setup $Setup (ExactQuiet $missing $oldVersion) 1603 $true
    Invoke-Setup $Setup (@(ExactQuiet $target $oldVersion) + '--relaunch') 1603 $true
    $id = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($data.ToUpperInvariant()))).Substring(0,16)
    $mutex = [Threading.Mutex]::new($false, ('Local\LootDrop-v2-' + $id))
    if (-not $mutex.WaitOne(0)) { $mutex.Dispose(); throw 'Cannot acquire fixture lock.' }
    try { Invoke-Setup $Setup (ExactQuiet $target $oldVersion) 1618 $true } finally { $mutex.ReleaseMutex(); $mutex.Dispose() }
    if ((Hash $exe) -cne $oldHash -or (RegistrySnapshot) -cne $registryBefore -or (Test-Path -LiteralPath $missing)) {
        throw 'A refused or busy request changed files or registration.'
    }
    Invoke-Setup $Setup (ExactQuiet $target $oldVersion) 0 $true
    if ((Hash $exe) -cne $expectedHash -or (VersionOf $exe) -cne "$NewVersion.0" -or
        (Get-ItemPropertyValue -LiteralPath $registration -Name DisplayVersion) -cne $NewVersion -or
        (RegistrySnapshot) -cne $registryBefore -or (Test-Path -LiteralPath $oldRegistration) -or
        (@((Get-ChildItem -LiteralPath (Split-Path -Parent $registration)).PSChildName | Sort-Object) -join "|") -cne $uninstallNames -or
        (Read-StartupValue) -cne $startup -or
        (Test-Path -LiteralPath $legacyStart) -or @(Get-ChildItem -LiteralPath $target -Filter '*quiet*').Count -ne 0) {
        throw 'Quiet update did not preserve registration, launcher or file boundaries.'
    }
    foreach ($entry in $preserved.GetEnumerator()) {
        if ((Hash $entry.Key) -cne $entry.Value) { throw "Quiet update changed preserved fixture: $($entry.Key)" }
    }
    Invoke-Setup $Setup (ExactQuiet $target $oldVersion) 1603 $true
    if ((Hash $exe) -cne $expectedHash) { throw 'Stale replay changed the installed executable.' }
}
$probe = Start-Process -FilePath $exe -ArgumentList '--report-update-feed' -PassThru -NoNewWindow
try {
    if (-not $probe.WaitForExit(20000)) { $probe.Kill($true); throw 'Installed update feed diagnostic timed out.' }
    if ($probe.ExitCode -ne $ExpectedFeedExit) { throw "Installed update feed mismatch (got exit $($probe.ExitCode))." }
} finally { $probe.Dispose() }
foreach ($entry in $preserved.GetEnumerator()) {
    if ((Hash $entry.Key) -cne $entry.Value) { throw 'Read-only feed diagnostic changed user or installation data.' }
}
$mode = if ($ExpectedFeedExit -eq 42) { 'regular install-over' } else { 'quiet update' }
"PASS: production packaged Setup 1.0.4 -> $NewVersion ${mode}: exact installed bytes and feed, no launch, registration identity/data/cache/shortcuts/startup preserved."
