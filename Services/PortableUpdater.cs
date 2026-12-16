using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace LootDrop.Services;

/// <summary>
/// One-click updates for portable copies (like RustyLlama): the SHA-256-verified portable ZIP's LootDrop.exe
/// replaces this copy's LootDrop.exe in place, and the old file is kept as LootDrop.exe.previous so it can be put
/// back. Windows lets a running program's file be renamed, so this works while LootDrop is open; the new copy
/// starts after this one exits. The LootDrop-Data folder is never touched.
/// </summary>
public static class PortableUpdater
{
    public const string ExeName = "LootDrop.exe";
    public const string PreviousName = "LootDrop.exe.previous";
    private const string StagedPrefix = "LootDrop.exe.update-";

    /// <summary>Why this copy can't update itself in place, or null when it can.</summary>
    public static string? WhyNot(string appFolder, string? exePath)
    {
        if (string.IsNullOrEmpty(exePath) || !Path.GetFileName(exePath).Equals(ExeName, StringComparison.OrdinalIgnoreCase))
            return "This copy isn't running as LootDrop.exe, so it can't replace itself.";
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder));
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return "Copies on a network folder can't update themselves.";
        var exeFolder = Path.GetDirectoryName(Path.GetFullPath(exePath)) ?? "";
        if (!string.Equals(Path.TrimEndingDirectorySeparator(exeFolder), folder, StringComparison.OrdinalIgnoreCase)) return "LootDrop.exe isn't in this copy's folder.";
        if (!File.Exists(exePath)) return "LootDrop.exe was not found in this copy's folder.";
        if ((File.GetAttributes(exePath) & FileAttributes.ReparsePoint) != 0) return "Linked program files are not supported.";
        try
        {
            var probe = Path.Combine(folder, ".lootdrop-write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "This folder is read-only, so download the ZIP and extract it yourself."; }
    }

    /// <summary>The file version of a program, as LootDrop reports its own version.</summary>
    public static Version? FileVersion(string path) =>
        Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out var version) ? version : null;

    /// <summary>
    /// Puts the ZIP's LootDrop.exe in place of this copy's. The ZIP must hold exactly one LootDrop.exe at its root,
    /// no bigger than the ZIP allows, whose file version is the release being installed; anything else changes nothing.
    /// </summary>
    public static void Apply(string zipPath, string appFolder, Version expected, Func<string, Version?>? readVersion = null)
    {
        readVersion ??= FileVersion;
        var folder = Path.GetFullPath(appFolder);
        var exe = Path.Combine(folder, ExeName);
        var previous = Path.Combine(folder, PreviousName);
        var staged = Path.Combine(folder, StagedPrefix + Guid.NewGuid().ToString("N"));
        if (!File.Exists(exe)) throw new IOException("LootDrop.exe was not found in this copy's folder.");
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entries = zip.Entries.Where(e => e.FullName.Equals(ExeName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (entries.Count != 1 || entries[0].FullName != ExeName) throw new InvalidDataException("The update package doesn't contain exactly one LootDrop.exe.");
                if (entries[0].Length <= 0 || entries[0].Length > UpdateService.MaxDownloadBytes) throw new InvalidDataException("The update's LootDrop.exe has an unexpected size.");
                entries[0].ExtractToFile(staged, overwrite: false);
            }
            var version = readVersion(staged);
            if (version == null || Normalize(version) != Normalize(expected))
                throw new InvalidDataException($"The update's LootDrop.exe is version {version?.ToString() ?? "unknown"}, not {expected.ToString(3)}.");
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(exe, previous);
            try { File.Move(staged, exe); }
            catch { File.Move(previous, exe); throw; }
        }
        finally { try { if (File.Exists(staged)) File.Delete(staged); } catch (Exception) { } }
    }

    /// <summary>Puts LootDrop.exe.previous back, used when the new copy can't be started.</summary>
    public static bool RestorePrevious(string appFolder)
    {
        var folder = Path.GetFullPath(appFolder);
        var exe = Path.Combine(folder, ExeName); var previous = Path.Combine(folder, PreviousName);
        if (!File.Exists(previous)) return false;
        var failed = Path.Combine(folder, "LootDrop.exe.failed-" + Guid.NewGuid().ToString("N"));
        if (File.Exists(exe)) File.Move(exe, failed);
        // If the previous version can't be moved back, keep the new one rather than leave the folder without LootDrop.exe.
        try { File.Move(previous, exe); }
        catch { if (File.Exists(failed) && !File.Exists(exe)) File.Move(failed, exe); throw; }
        try { File.Delete(failed); } catch (Exception) { }
        return true;
    }

    /// <summary>Removes leftovers from an interrupted update; never the previous version.</summary>
    public static void CleanUp(string appFolder)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(appFolder, "LootDrop.exe.*").Where(f =>
                Path.GetFileName(f).StartsWith(StagedPrefix, StringComparison.Ordinal) || Path.GetFileName(f).StartsWith("LootDrop.exe.failed-", StringComparison.Ordinal)))
                try { File.Delete(file); } catch (Exception) { }
        }
        catch (Exception) { }
    }

    private static Version Normalize(Version v) => ReleaseVersion.Normalize(v);

    /// <summary>The "--after-update &lt;pid&gt;" switch the updated copy is started with, so it waits for the old one to exit.</summary>
    public static int? AfterUpdateProcess(string[] args)
    {
        var at = Array.FindIndex(args, a => a.Equals("--after-update", StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid > 0 ? pid : null;
    }

    /// <summary>Waits up to 30 seconds for the copy that installed the update to exit.</summary>
    public static void WaitForExit(int processId)
    {
        try { using var old = Process.GetProcessById(processId); old.WaitForExit(30000); }
        catch (ArgumentException) { } // already gone
        catch (Exception) { }
    }
}
