using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LootDrop.Services;

/// <summary>Explicitly scoped file-and-version replacement. Never calls interactive Setup or default discovery.</summary>
[SupportedOSPlatform("windows")]
public static class QuietUpdateOnly
{
    public const int Busy = 1618;
    private const string Mode = "--quiet-update-only";
    private const string PathArg = "--expected-install-dir";
    private const string VersionArg = "--expected-installed-version";
    public static bool Requested(string[] args) => args.Any(a =>
        a.Equals(Mode, StringComparison.OrdinalIgnoreCase) || a.Equals(PathArg, StringComparison.OrdinalIgnoreCase) ||
        a.Equals(VersionArg, StringComparison.OrdinalIgnoreCase) || a.StartsWith(Mode + "=", StringComparison.OrdinalIgnoreCase) ||
        a.StartsWith(PathArg + "=", StringComparison.OrdinalIgnoreCase) || a.StartsWith(VersionArg + "=", StringComparison.OrdinalIgnoreCase));

    public static bool TryParse(string[] args, out string folder, out Version expected)
    {
        folder = ""; expected = new Version(0, 0, 0);
        if (args.Length != 5 || args[0] != Mode || args[1] != PathArg || args[3] != VersionArg ||
            !Regex.IsMatch(args[4], @"\A(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\z", RegexOptions.CultureInvariant) ||
            !Version.TryParse(args[4], out var version) || !Installation.IsSafeTarget(args[2])) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[2]));
        if (!Installation.SameFolder(full, args[2]) || full.IndexOf(':', 2) >= 0 ||
            !Path.TrimEndingDirectorySeparator(args[2]).Equals(full, StringComparison.OrdinalIgnoreCase)) return false;
        folder = full; expected = version;
        return true;
    }

    public static int Run(string[] args, Version next, Func<Stream?> embeddedPayload)
    {
        try
        {
            if (!TryParse(args, out var folder, out var expected) || next <= expected) return Installation.ExitFailed;
            var installation = new Installation();
            using var registration = Registry.CurrentUser.OpenSubKey(installation.UninstallKey, writable: true);
            if (registration == null) return Installation.ExitFailed;
            bool Registered()
            {
                using var current = Registry.CurrentUser.OpenSubKey(installation.UninstallKey);
                using var legacy = Registry.CurrentUser.OpenSubKey(installation.InnoUninstallKey);
                if (legacy != null || current == null) return false;
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var competing = machine.OpenSubKey(installation.UninstallKey);
                    using var oldMachine = machine.OpenSubKey(installation.InnoUninstallKey);
                    if (competing != null || oldMachine != null) return false;
                }
                object? Read(string key) => current.GetValue(key, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                return Read("DisplayName") as string == Installation.ProductName && Read("Publisher") as string == Installation.Publisher &&
                    Read("InstallLocation") is string location && Path.IsPathFullyQualified(location) && Installation.SameFolder(location, folder) &&
                    Read("DisplayVersion") as string == expected.ToString(3) &&
                    Read("UninstallString") as string == "\"" + Path.Combine(folder, Installation.ExeName) + "\" --uninstall";
            }
            if (!Registered() || !ValidFiles(folder, expected, Installation.ProgramVersion)) return Installation.ExitFailed;
            using var instance = SingleInstance.TryAcquire(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LootDrop"));
            if (instance == null || AnyLootDropProcess()) return Busy;
            return Replace(folder, expected, next, embeddedPayload, Registered, Installation.ProgramVersion,
                () => AnyLootDropProcess(),
                () =>
                {
                    using var current = Registry.CurrentUser.OpenSubKey(installation.UninstallKey, writable: true)
                        ?? throw new IOException("The registered install disappeared.");
                    if (!Registered()) throw new IOException("The registered install changed.");
                    current.SetValue("DisplayVersion", next.ToString(3), RegistryValueKind.String);
                });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or SecurityException)
        { return Installation.ExitFailed; }
    }

    private static bool AnyLootDropProcess()
    {
        var processes = Process.GetProcessesByName("LootDrop");
        try { return processes.Length != 0; }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    private static bool ValidFiles(string folder, Version expected, Func<string, Version?> versionOf)
    {
        var exe = Path.Combine(folder, Installation.ExeName);
        var manifest = Path.Combine(folder, Installation.ManifestName);
        var portable = Path.Combine(folder, Installation.PortableDataFolder);
        return Installation.IsSafeTarget(folder) && Installation.CheckPlainPath(exe) && Installation.CheckPlainPath(manifest) &&
            Installation.CheckPlainPath(portable) && File.Exists(exe) && !Directory.Exists(portable) && !File.Exists(portable) &&
            Installation.ReadProgramFiles(folder) is { Count: 1 } files && files[0] == Installation.ExeName &&
            versionOf(exe) == expected;
    }

    internal static int Replace(string folder, Version expected, Version next, Func<Stream?> embeddedPayload,
        Func<bool> registered, Func<string, Version?> versionOf, Func<bool> busy, Action commitVersion,
        Action<string, string, string?>? replaceFile = null)
    {
        if (next <= expected || !registered() || !ValidFiles(folder, expected, versionOf)) return Installation.ExitFailed;
        if (busy()) return Busy;
        var exe = Path.Combine(folder, Installation.ExeName);
        var staged = Path.Combine(folder, ".quiet-update-" + Guid.NewGuid().ToString("N") + ".exe");
        var backup = Path.Combine(folder, "LootDrop-quiet-recovery-" + Guid.NewGuid().ToString("N") + ".exe");
        byte[]? original = null, candidate = null;
        bool replaceAttempted = false;
        bool stagedOwned = false, swapped = false, committed = false;
        try
        {
            using (var stream = embeddedPayload() ?? throw new InvalidDataException("Missing embedded payload."))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var entries = zip.Entries.Where(e => e.FullName != "LootDrop-Data/README.txt").ToArray();
                if (entries.Length != 1 || entries[0].FullName != Installation.ExeName || entries[0].Length <= 0 ||
                    entries[0].Length > Installation.MaxPayloadBytes || zip.Entries.Count > 2)
                    return Installation.ExitFailed;
                using var input = entries[0].Open();
                using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stagedOwned = true;
                input.CopyTo(output); output.Flush(true);
            }
            if (!Installation.CheckPlainPath(staged) || !Installation.CheckPlainPath(backup) || File.Exists(backup) || Directory.Exists(backup) || versionOf(staged) != next)
                return Installation.ExitFailed;
            candidate = Hash(staged);
            if (busy()) return Busy;
            if (!registered() || !ValidFiles(folder, expected, versionOf)) return Installation.ExitFailed;
            original = Hash(exe);
            replaceAttempted = true;
            (replaceFile ?? ReplaceWithBackup)(staged, exe, backup);
            swapped = true;
            if (!Installation.CheckPlainPath(exe) || versionOf(exe) != next || !Hash(exe).SequenceEqual(candidate))
                return Installation.ExitFailed;
            commitVersion();
            committed = true;
            return Installation.ExitSuccess;
        }
        catch (IOException ex) when (!swapped && ((ex.HResult & 0xffff) is 32 or 33)) { return Busy; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or SecurityException)
        { return Installation.ExitFailed; }
        finally
        {
            // Windows may have made the backup or moved the destination before File.Replace reports failure.
            if (!committed && replaceAttempted && original != null && candidate != null)
                RecoverVerifiedOriginal(exe, backup, original, candidate);
            if (stagedOwned) DeleteOurFile(staged);
            if (committed) DeleteOurFile(backup);
        }
    }

    private static void ReplaceWithBackup(string staged, string exe, string? backup) =>
        File.Replace(staged, exe, backup, ignoreMetadataErrors: false);

    private static void RecoverVerifiedOriginal(string exe, string backup, byte[] original, byte[] candidate)
    {
        try
        {
            if (!Installation.CheckPlainPath(backup) || !Installation.CheckPlainPath(exe) || !File.Exists(backup) ||
                !Hash(backup).SequenceEqual(original)) return;
            if (!File.Exists(exe)) File.Move(backup, exe, overwrite: false);
            else
            {
                var current = Hash(exe);
                if (current.SequenceEqual(candidate)) ReplaceWithBackup(backup, exe, null);
                // Unknown or already-original destination: do not overwrite it. Keep the recovery file.
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // An independently failed recovery must keep the verified, distinctly named original for manual recovery.
        }
    }

    private static byte[] Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return SHA256.HashData(stream);
    }

    private static void DeleteOurFile(string file)
    {
        try { if (Installation.CheckPlainPath(file)) File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
