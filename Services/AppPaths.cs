using System;
using System.IO;

namespace LootDrop.Services;

/// <summary>
/// Where LootDrop keeps its data. Installed copies use %LOCALAPPDATA%\LootDrop. A portable copy whose
/// folder contains a writable "LootDrop-Data" folder keeps everything there instead, so it can run from a
/// USB stick (ported from RustyLlama's portable Data folder).
/// </summary>
public static class AppPaths
{
    public const string PortableFolderName = "LootDrop-Data";

    public static string LocalDataRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LootDrop");

    private static readonly Lazy<(string Root, bool Portable)> Resolved = new(() => Resolve(AppContext.BaseDirectory));
    public static string DataRoot => Resolved.Value.Root;
    public static bool IsPortable => Resolved.Value.Portable;

    /// <summary>
    /// Uses the portable data folder only when it already exists next to the app and can be written.
    /// Anything else (installed copy, read-only folder, junction) keeps the normal per-user folder.
    /// </summary>
    public static (string Root, bool Portable) Resolve(string appDirectory)
    {
        try
        {
            var candidate = Path.Combine(Path.GetFullPath(appDirectory), PortableFolderName);
            var info = new DirectoryInfo(candidate);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return (LocalDataRoot, false);
            var probe = Path.Combine(candidate, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return (candidate, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (LocalDataRoot, false);
        }
    }

    /// <summary>True when this executable is the per-user installed copy that the Setup package updates.</summary>
    public static bool IsInstalledCopy(string appDirectory, string localAppData)
    {
        var actual = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory));
        return actual.Equals(Path.GetFullPath(Path.Combine(localAppData, "Programs", "LootDrop")), StringComparison.OrdinalIgnoreCase) ||
            actual.Equals(Path.GetFullPath(Path.Combine(localAppData, InstallLayout.SuiteFolderName, "LootDrop")), StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>True for a copy LootDrop Setup (or the old Inno installer) installed: the default folder, or the folder its Installed apps entry names.</summary>
    public static bool IsInstalled => !IsPortable && InstalledByRegistration.Value;
    private static readonly Lazy<bool> InstalledByRegistration = new(() =>
        IsInstalledCopy(AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) ||
        OperatingSystem.IsWindows() && new Installation().ExistingFolder() is { } registered && Installation.SameFolder(registered, AppContext.BaseDirectory));
}
