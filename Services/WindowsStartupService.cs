using Microsoft.Win32;
using System;
using System.IO;

namespace LootDrop.Services;

// Current-user Run registration only. Without --tray, both logon and explicit launches open normally.
public static class WindowsStartupService
{
    private const string RunKey = Installation.DefaultRunKey;
    private const string ValueName = Installation.RunValueName;

    private static string? HostedAssembly(string process) =>
        Path.GetFileName(process).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(AppContext.BaseDirectory, "LootDrop.dll") : null;

    public static bool? GetRegisteredTrayMode()
    {
        var process = Environment.ProcessPath;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(process)) return null;
        try
        {
            using var registry = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return Installation.RegisteredTrayMode(registry?.GetValue(ValueName) as string, process, HostedAssembly(process));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    public static void SetEnabled(bool enabled, bool inTray)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Start with Windows is only available on Windows.");

        using var registry = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Could not open the Windows startup key.");

        if (!enabled)
        {
            registry.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var process = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(process))
            throw new InvalidOperationException("Could not determine the program location.");

        registry.SetValue(ValueName, Installation.StartupCommand(process, inTray, HostedAssembly(process)), RegistryValueKind.String);
    }
}
