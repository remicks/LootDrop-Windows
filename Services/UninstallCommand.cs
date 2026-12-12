using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace LootDrop.Services;

/// <summary>
/// "LootDrop.exe --uninstall [--quiet]", the command Windows Installed apps (and DegenHub) run for a copy installed by LootDrop Setup.
/// Removes the program files, shortcuts, startup entry and registration; the collection in %LOCALAPPDATA%\LootDrop is kept.
/// Exit codes: 0 removed, 1602 the user said No, 1603 LootDrop is running or removal failed, 1605 this copy wasn't installed by setup.
/// </summary>
[SupportedOSPlatform("windows")]
public static class UninstallCommand
{
    public static bool Requested(string[] args) => Array.Exists(args, a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        var quiet = Array.Exists(args, a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        var install = new Installation();
        if (install.ExistingFolder() is not { } registered || !Installation.SameFolder(registered, folder))
        {
            Tell(quiet, "This copy of LootDrop wasn't installed with LootDrop Setup, so there is nothing to uninstall. Exit it and delete its folder to remove it:\n" + folder, Information);
            return Installation.ExitNotInstalled;
        }
        // Holding the single-instance lock keeps LootDrop from starting while its files are removed.
        using var instance = SingleInstance.TryAcquire(AppPaths.DataRoot);
        if (instance == null)
        {
            Tell(quiet, "LootDrop is running. Choose Exit LootDrop from its tray menu, then uninstall again.", Information);
            return Installation.ExitFailed;
        }
        if (!quiet && MessageBoxW(IntPtr.Zero, "Remove LootDrop from this PC?\n\nThis removes LootDrop's program files from:\n" + folder +
                "\n\nYour collection and settings in " + AppPaths.LocalDataRoot + " are kept in case you reinstall.", Title, YesNo | Question | DefaultSecond) != IdYes)
            return Installation.ExitCancelled;
        try
        {
            Environment.CurrentDirectory = Path.GetTempPath();
            install.Uninstall(folder, Installation.TrashFolderFor(folder));
            Tell(quiet, "LootDrop was removed. Your collection and settings were kept in " + AppPaths.LocalDataRoot + ".", Information);
            return Installation.ExitSuccess;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            Tell(quiet, "LootDrop could not be fully removed: " + ex.Message, Warning);
            return Installation.ExitFailed;
        }
    }

    private const string Title = "Uninstall LootDrop";
    private const uint YesNo = 0x4, Information = 0x40, Warning = 0x30, Question = 0x20, DefaultSecond = 0x100;
    private const int IdYes = 6;
    private static void Tell(bool quiet, string text, uint icon) { if (!quiet) MessageBoxW(IntPtr.Zero, text, Title, icon); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
