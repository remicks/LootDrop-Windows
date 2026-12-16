using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LootDrop.Services;

public static class InstallLayout
{
    public const string SuiteFolderName = "Degenerate Apps";
}

/// <summary>
/// Per-user installation used by LootDrop Setup and by "LootDrop.exe --uninstall" (ported from RustyLlama's):
/// program files, shortcuts, start with Windows and the Windows "Installed apps" entry. No administrator rights.
/// LootDrop's collection and settings live in %LOCALAPPDATA%\LootDrop and are never touched here.
/// Setup also takes over installs made by the old Inno Setup installer, so there is only one Installed apps entry.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Installation
{
    public const string ProductName = "LootDrop", Publisher = "Degenerates Inc.", ExeName = "LootDrop.exe";
    public const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    /// <summary>The registry key name under <see cref="UninstallRoot"/> (HKCU) that setup registers.</summary>
    public const string KeyName = "LootDrop";
    /// <summary>The AppId of the Inno Setup installer used up to 0.8.3. Its key is <c>{AppId}_is1</c>.</summary>
    public const string InnoAppId = "{ED3AB605-01BD-4EE3-8BDD-5BEE14226B1F}";
    /// <summary>Lists the program files setup put in the install folder, relative to it. Uninstall removes only these.</summary>
    public const string ManifestName = ".lootdrop-files.json";
    /// <summary>The portable ZIP's data folder. Installed copies keep data in %LOCALAPPDATA%\LootDrop, so it is never installed.</summary>
    public const string PortableDataFolder = "LootDrop-Data";
    private const string BackupPrefix = ".setup-backup-";
    public const long MaxPayloadBytes = 1024L * 1024 * 1024;
    /// <summary>Exit codes of setup and of --uninstall. 1602 follows MSI: the user cancelled and nothing changed.</summary>
    public const int ExitSuccess = 0, ExitCancelled = 1602, ExitFailed = 1603, ExitNotInstalled = 1605;

    public const string SuiteFolderName = InstallLayout.SuiteFolderName;
    public static string DefaultFolder => DefaultFolderFor(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    public static string DefaultFolderFor(string localAppData) => Path.Combine(localAppData, SuiteFolderName, ProductName);
    public static string ResolveSetupFolder(string? requested, string? existing, string localAppData) =>
        requested ?? existing ?? DefaultFolderFor(localAppData);
    public string UninstallKey { get; init; } = UninstallRoot + @"\" + KeyName;
    public string InnoUninstallKey { get; init; } = UninstallRoot + @"\" + InnoAppId + "_is1";
    public const string DefaultRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public string RunKey { get; init; } = DefaultRunKey;
    public const string RunValueName = "LootDrop";
    public string StartMenuFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    public string DesktopFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public string StartMenuShortcut => Path.Combine(StartMenuFolder, SuiteFolderName, "LootDrop.lnk");
    public string LegacyStartMenuShortcut => Path.Combine(StartMenuFolder, "LootDrop.lnk");
    public string DesktopShortcut => Path.Combine(DesktopFolder, "LootDrop.lnk");

    /// <summary>Folder of an existing per-user install: setup's own entry first, then an old Inno Setup entry.</summary>
    public string? ExistingFolder() => RegisteredFolder(UninstallKey) ?? RegisteredFolder(InnoUninstallKey);

    /// <summary>True when the old Inno Setup entry points at <paramref name="folder"/>.</summary>
    public bool IsInnoInstall(string folder) => RegisteredFolder(InnoUninstallKey) is { } inno && SameFolder(inno, folder);

    /// <summary>The InstallLocation of a registration, when it is a local folder that holds LootDrop.exe.</summary>
    public static string? RegisteredFolder(string key)
    {
        try
        {
            using var registration = Registry.CurrentUser.OpenSubKey(key);
            if (registration?.GetValue("InstallLocation", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string location) return null;
            if (location.Length is 0 or > 1024 || !Path.IsPathFullyQualified(location) || location.StartsWith(@"\\", StringComparison.Ordinal) || location.StartsWith("//", StringComparison.Ordinal)) return null;
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
            return File.Exists(Path.Combine(folder, ExeName)) ? folder : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return null; }
    }

    public static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>A dedicated local folder: never a drive root, network path or a shared folder that holds other things.</summary>
    public static bool IsSafeTarget(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal)) return false;
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (Path.GetFileName(full).Equals(SuiteFolderName, StringComparison.OrdinalIgnoreCase)) return false;
        if (full.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || full.Contains('*') || full.Contains('?')) return false;
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] forbidden = [Path.GetPathRoot(full) ?? "", Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            localAppData, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(localAppData, "Programs"), Path.Combine(localAppData, SuiteFolderName), Path.Combine(localAppData, "Temp"),
            // The collection lives here; installing into it would mix program files with user data.
            Path.Combine(localAppData, "LootDrop")];
        return !forbidden.Any(f => f.Length > 0 && string.Equals(Path.TrimEndingDirectorySeparator(f), full, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for a folder that does not exist yet, is empty, or already holds LootDrop. Setup never installs into a folder with unrelated files.</summary>
    public static bool IsEmptyOrExistingInstall(string folder)
    {
        try { return !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any() || File.Exists(Path.Combine(folder, ExeName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static IReadOnlyList<string>? ReadProgramFiles(string folder)
    {
        try
        {
            var path = Path.Combine(folder, ManifestName);
            if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return null;
            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A relative path inside the install folder, or null for anything that could point outside it.</summary>
    public static string? SafeRelative(string path)
    {
        var relative = path.Replace('/', Path.DirectorySeparatorChar);
        if (relative.Length == 0 || Path.IsPathRooted(relative) || relative.Contains(':') || relative.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        var parts = relative.Split(Path.DirectorySeparatorChar);
        return parts.Any(p => p is "" or "." or ".." || p.EndsWith('.') || p.EndsWith(' ')) ? null : relative;
    }

    /// <summary>Adds files to the folder's program-file list; updates only ever add to it.</summary>
    public static void RecordProgramFiles(string folder, IEnumerable<string> relativeFiles)
    {
        var all = new SortedSet<string>(ReadProgramFiles(folder) ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var file in relativeFiles) if (SafeRelative(file) is { } relative) all.Add(relative);
        var path = Path.Combine(folder, ManifestName);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(all.ToList()));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Where uninstall moves files that are in use: a folder on the same drive as the install, so the move never turns into a copy.</summary>
    public static string TrashFolderFor(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var temp = Path.GetTempPath();
        var name = "LootDrop-uninstall-" + Guid.NewGuid().ToString("N");
        if (string.Equals(Path.GetPathRoot(temp), Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) return Path.Combine(temp, name);
        return Path.Combine(Path.GetDirectoryName(full) ?? Path.GetPathRoot(full)!, "." + name);
    }

    /// <summary>The LootDrop.exe version setup and the in-app updater compare: major.minor.build.</summary>
    public static Version? ProgramVersion(string exe)
    {
        var info = FileVersionInfo.GetVersionInfo(exe);
        return Version.TryParse(info.FileVersion, out var v) ? ReleaseVersion.Normalize(v) : null;
    }

    /// <summary>
    /// Unpacks the portable ZIP into a new folder under <paramref name="workFolder"/>. Only plain relative files are accepted,
    /// the portable LootDrop-Data folder is left out, and LootDrop.exe must be at the root (with <paramref name="expected"/>'s version, when given).
    /// </summary>
    public static string ExtractPayload(string zipPath, string workFolder, Version? expected)
    {
        var staged = Path.Combine(workFolder, "app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staged);
        long total = 0; var sawExe = false;
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            if (zip.Entries.Count > 2000) throw new InvalidDataException("The setup package has too many files.");
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                var relative = SafeRelative(entry.FullName) ?? throw new InvalidDataException("The setup package contains an unsafe path: " + entry.FullName);
                if (relative.Split(Path.DirectorySeparatorChar)[0].Equals(PortableDataFolder, StringComparison.OrdinalIgnoreCase)) continue;
                total += entry.Length;
                if (entry.Length < 0 || total > MaxPayloadBytes) throw new InvalidDataException("The setup package is larger than expected.");
                if (relative.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                {
                    if (sawExe || entry.FullName != ExeName) throw new InvalidDataException("The setup package must contain exactly one LootDrop.exe.");
                    sawExe = true;
                }
                var target = Path.Combine(staged, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: false);
            }
        }
        if (!sawExe) throw new InvalidDataException("The setup package does not contain LootDrop.exe.");
        if (expected != null && ProgramVersion(Path.Combine(staged, ExeName)) is var version && version != ReleaseVersion.Normalize(expected))
            throw new InvalidDataException($"The setup package holds LootDrop {version?.ToString() ?? "of an unknown version"}, not {expected.ToString(3)}.");
        return staged;
    }

    /// <summary>
    /// Installs the portable ZIP into <paramref name="folder"/>. Files that are replaced are moved aside first and put back if
    /// anything fails, so an existing install keeps working. Returns the installed files, relative to the folder.
    /// </summary>
    public static IReadOnlyList<string> InstallFiles(string zipPath, string folder, string workFolder, Version? expected)
    {
        if (!IsSafeTarget(folder)) throw new InvalidOperationException("Choose a dedicated folder for LootDrop, not " + folder + ".");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!IsEmptyOrExistingInstall(folder)) throw new InvalidOperationException("That folder already has other files in it. Choose an empty folder or an existing LootDrop folder.");
        if (!CheckPlainPath(folder)) throw new InvalidOperationException("Linked install folders are not supported.");
        var staged = ExtractPayload(zipPath, workFolder, expected);
        try
        {
            Directory.CreateDirectory(folder);
            RemoveOldBackups(folder);
            var backup = Path.Combine(folder, BackupPrefix + Guid.NewGuid().ToString("N"));
            var files = Directory.EnumerateFiles(staged, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(staged, f)).ToList();
            var moved = new List<string>(); var added = new List<string>();
            try
            {
                foreach (var relative in files)
                {
                    var target = Path.Combine(folder, relative);
                    if (!CheckPlainPath(target)) throw new InvalidOperationException("Linked program paths are not supported.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (File.Exists(target))
                    {
                        if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidOperationException("Linked program files are not supported: " + relative);
                        var aside = Path.Combine(backup, relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                        File.Move(target, aside);
                        moved.Add(relative);
                    }
                    else added.Add(relative);
                    File.Copy(Path.Combine(staged, relative), target, overwrite: false);
                }
                RecordProgramFiles(folder, files);
            }
            catch
            {
                foreach (var relative in added) try { File.Delete(Path.Combine(folder, relative)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                foreach (var relative in moved) try { File.Move(Path.Combine(backup, relative), Path.Combine(folder, relative), overwrite: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
            RemoveOldBackups(folder);
            return files;
        }
        finally { try { Directory.Delete(staged, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    private static void RemoveOldBackups(string folder)
    {
        foreach (var old in Directory.EnumerateDirectories(folder, BackupPrefix + "*").Where(CheckPlainPath))
            try { Directory.Delete(old, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Writes the Installed apps entry: HKCU\...\Uninstall\LootDrop.</summary>
    public void Register(string folder, long bytes, Version version)
    {
        var exe = Path.Combine(folder, ExeName);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", ProductName); key.SetValue("DisplayVersion", version.ToString(3)); key.SetValue("Publisher", Publisher);
        key.SetValue("InstallLocation", folder); key.SetValue("DisplayIcon", exe + ",0");
        key.SetValue("UninstallString", "\"" + exe + "\" --uninstall"); key.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
        key.SetValue("URLInfoAbout", "https://github.com/" + "remicks/LootDrop-Windows"); key.SetValue("HelpLink", "https://github.com/remicks/LootDrop-Windows/issues");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord); key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, bytes / 1024), RegistryValueKind.DWord);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Removes what the old Inno Setup installer left in <paramref name="folder"/> (its uninstaller files and Installed apps entry).</summary>
    public void RemoveInnoLeftovers(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "unins*").Where(f => InnoUninstallerFile.IsMatch(Path.GetFileName(f))))
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        using (var inno = Registry.CurrentUser.OpenSubKey(InnoUninstallKey))
        {
            if (inno == null) return;
            var location = inno.GetValue("InstallLocation") as string;
            // Only the entry for this folder (or one whose folder is gone) belongs to the install being replaced.
            if (location != null && Path.IsPathFullyQualified(location) && Directory.Exists(location) && !SameFolder(location, folder)) return;
        }
        Registry.CurrentUser.DeleteSubKeyTree(InnoUninstallKey, false);
    }
    private static readonly Regex InnoUninstallerFile = new(@"\Aunins[0-9]{3}\.(exe|dat|msg)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string RunCommand(string folder, bool inTray = true) => StartupCommand(Path.Combine(folder, ExeName), inTray);
    /// <summary>The start with Windows command, shared with WindowsStartupService so both write the same value.</summary>
    public static string StartupCommand(string executable, bool inTray = true, string? assembly = null) =>
        "\"" + executable + "\"" + (assembly == null ? "" : " \"" + assembly + "\"") + (inTray ? " --tray" : "");
    public static bool? RegisteredTrayMode(string? command, string executable, string? assembly = null) =>
        string.Equals(command, StartupCommand(executable, true, assembly), StringComparison.OrdinalIgnoreCase) ? true :
        string.Equals(command, StartupCommand(executable, false, assembly), StringComparison.OrdinalIgnoreCase) ? false : null;
    public bool StartsWithWindows() => StartupTrayMode().HasValue;
    public bool? StartupTrayMode()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            return run?.GetValue(RunValueName) is string command
                ? command.TrimEnd().EndsWith(" --tray", StringComparison.OrdinalIgnoreCase) : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
    /// <summary>The same HKCU Run value LootDrop's own Start with Windows setting writes.</summary>
    public void SetStartWithWindows(string folder, bool enabled, bool inTray = true)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValueName, RunCommand(folder, inTray)); else key.DeleteValue(RunValueName, false);
    }

    public bool HasStartMenuShortcut(string folder) =>
        IsOwnedShortcut(StartMenuShortcut, folder) || IsOwnedShortcut(LegacyStartMenuShortcut, folder);

    public bool HasDesktopShortcut(string folder) => IsOwnedShortcut(DesktopShortcut, folder);

    public void MigrateStartMenuShortcut(string folder)
    {
        if (IsOwnedShortcut(LegacyStartMenuShortcut, folder) && EnsureShortcut(StartMenuShortcut, folder))
            DeleteOwnedShortcut(LegacyStartMenuShortcut, folder);
    }

    public void CreateShortcuts(string folder, bool startMenu, bool desktop)
    {
        if (startMenu)
        {
            if (EnsureShortcut(StartMenuShortcut, folder)) DeleteOwnedShortcut(LegacyStartMenuShortcut, folder);
        }
        else
        {
            DeleteOwnedShortcut(StartMenuShortcut, folder);
            DeleteOwnedShortcut(LegacyStartMenuShortcut, folder);
        }
        if (desktop) EnsureShortcut(DesktopShortcut, folder);
        else DeleteOwnedShortcut(DesktopShortcut, folder);
    }

    private static bool IsOwnedShortcut(string path, string folder)
    {
        try
        {
            if (!CheckPlainPath(path) || !File.Exists(path)) return false;
            return Shortcut.Read(path) is { Target: { } target, Arguments: "" } && Path.IsPathFullyQualified(target) &&
                SameFolder(target, Path.Combine(folder, ExeName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return false; }
    }

    /// <summary>Removes a "Degenerate Apps" folder that uninstall left empty. A sibling app keeps it non-empty, so it stays.</summary>
    private static void RemoveEmptySuiteFolder(string? path)
    {
        if (path == null || !Path.GetFileName(path).Equals(SuiteFolderName, StringComparison.OrdinalIgnoreCase)) return;
        try { if (Directory.Exists(path) && CheckPlainPath(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static bool CheckPlainPath(string path)
    {
        var ancestors = new Stack<string>();
        for (string? item = path; item != null; item = Path.GetDirectoryName(item)) ancestors.Push(item);
        foreach (var item in ancestors)
        {
            try
            {
                if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint)) return false;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        }
        return true;
    }

    private static bool EnsureShortcut(string path, string folder)
    {
        if (!CheckPlainPath(path)) return false;
        if (File.Exists(path) || Directory.Exists(path)) return IsOwnedShortcut(path, folder);
        var parent = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        if (!CheckPlainPath(path)) return false;
        var staging = Path.Combine(parent, $".lootdrop-link-{Guid.NewGuid():N}.lnk");
        try
        {
            Shortcut.Create(staging, Path.Combine(folder, ExeName), folder, "Your free game radar");
            if (!IsOwnedShortcut(staging, folder) || !CheckPlainPath(path)) return false;
            try { File.Move(staging, path, overwrite: false); }
            catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { return IsOwnedShortcut(path, folder); }
            return IsOwnedShortcut(path, folder);
        }
        finally
        {
            if (CheckPlainPath(staging) && File.Exists(staging)) File.Delete(staging);
        }
    }

    private static void DeleteOwnedShortcut(string path, string folder)
    {
        if (IsOwnedShortcut(path, folder)) File.Delete(path);
    }
    /// <summary>
    /// Removes the program files of the install in <paramref name="folder"/>, then its shortcuts, startup entry and registration.
    /// Only files setup put there are removed (its program-file list, update backups and old Inno uninstaller files); anything else is kept,
    /// and so is the collection in %LOCALAPPDATA%\LootDrop. Files in use (including the running LootDrop.exe, which Windows lets us rename)
    /// are moved into <paramref name="trash"/>, which must be on the same drive.
    /// </summary>
    public void Uninstall(string folder, string trash)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!IsSafeTarget(folder) || !CheckPlainPath(Path.Combine(folder, ExeName)) || !File.Exists(Path.Combine(folder, ExeName))) throw new InvalidOperationException("This does not look like a LootDrop install folder: " + folder);
        var root = folder + Path.DirectorySeparatorChar;
        var exe = Path.Combine(folder, ExeName);
        var listed = (ReadProgramFiles(folder) ?? []).Select(SafeRelative).OfType<string>().Select(r => Path.GetFullPath(Path.Combine(root, r)))
            .Where(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        var plainTree = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        var extras = new[] { ManifestName, "LootDrop.exe.previous" }.Select(n => Path.Combine(folder, n))
            .Concat(Directory.EnumerateFiles(folder, "unins*").Where(f => InnoUninstallerFile.IsMatch(Path.GetFileName(f))))
            .Concat(Directory.EnumerateDirectories(folder, BackupPrefix + "*").Where(CheckPlainPath).SelectMany(d => Directory.EnumerateFiles(d, "*", plainTree)));
        var files = listed.Concat(extras).Append(exe).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
        // Files first: if this fails, the Installed apps entry stays so the user can try again.
        foreach (var file in files.Where(f => CheckPlainPath(f) && File.Exists(f)))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var target = Path.Combine(trash, Path.GetRelativePath(folder, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target, true);
            }
        }
        foreach (var dir in Directory.EnumerateDirectories(folder, "*", plainTree).OrderByDescending(d => d.Length))
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        try { if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach (var link in new[] { StartMenuShortcut, LegacyStartMenuShortcut, DesktopShortcut })
            try { DeleteOwnedShortcut(link, folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        RemoveEmptySuiteFolder(Path.GetDirectoryName(folder));
        RemoveEmptySuiteFolder(Path.GetDirectoryName(StartMenuShortcut));
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true))
            if (run?.GetValue(RunValueName) is string command && command.Contains(root, StringComparison.OrdinalIgnoreCase)) run.DeleteValue(RunValueName, false);
        if (IsInnoInstall(folder) || RegisteredFolder(InnoUninstallKey) == null) Registry.CurrentUser.DeleteSubKeyTree(InnoUninstallKey, false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }
}

/// <summary>.lnk files through the Windows shell link COM object.</summary>
/// <summary>LootDrop versions are major.minor.build everywhere: release tags, FileVersion (with a .0 revision) and setup.</summary>
public static class ReleaseVersion
{
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}

[SupportedOSPlatform("windows")]
public static class Shortcut
{
    public static void Create(string path, string target, string workingFolder, string description, int iconIndex = 0, string? arguments = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(target); link.SetWorkingDirectory(workingFolder); link.SetDescription(description); link.SetIconLocation(target, iconIndex);
            if (arguments != null) link.SetArguments(arguments);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }
    public static string? TargetOf(string path) => Read(path)?.Target;

    internal static (string Target, string Arguments)? Read(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var buffer = new char[1024]; link.GetPath(buffer, buffer.Length, IntPtr.Zero, 0);
            var args = new char[32768]; link.GetArguments(args, args.Length);
            var target = new string(buffer).TrimEnd('\0');
            return target.Length > 0 ? (target, new string(args).TrimEnd('\0')) : null;
        }
        catch (COMException) { return null; }
        finally { Marshal.FinalReleaseComObject(link); }
    }
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] file, int max, IntPtr data, int flags);
        void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] name, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] dir, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] args, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key); void SetHotkey(short key); void GetShowCmd(out int cmd); void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] path, int max, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved); void Resolve(IntPtr hwnd, int flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
