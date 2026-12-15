using LootDrop.Services;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class SuiteLayoutChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        var local = Path.Combine(root, "local");
        var current = Path.Combine(local, "Degenerate Apps", "LootDrop");
        var legacy = Path.Combine(local, "Programs", "LootDrop");
        var custom = Path.Combine(root, "Existing Dedicated");
        check(Installation.ResolveSetupFolder(null, null, local) == current, "Fresh setup defaults to the per-user suite folder");
        check(Installation.ResolveSetupFolder(null, custom, local) == custom &&
              Installation.ResolveSetupFolder(null, legacy, local) == legacy, "Registered custom and older default locations remain unchanged");
        check(AppPaths.IsInstalledCopy(current, local) && AppPaths.IsInstalledCopy(legacy, local), "App updater recognizes both installed defaults");

        check(!Installation.IsSafeTarget(Path.GetDirectoryName(current)!) && Installation.IsSafeTarget(current),
            "Shared parent is not an install or uninstall target");
        Directory.CreateDirectory(legacy);
        var own = Path.Combine(legacy, "LootDrop.exe");
        var peer = Path.Combine(legacy, "Other.exe");
        File.WriteAllText(own, "fixture");
        File.WriteAllText(peer, "fixture");
        var install = new Installation { StartMenuFolder = Path.Combine(root, "Start"), DesktopFolder = Path.Combine(root, "Desktop") };
        Shortcut.Create(install.LegacyStartMenuShortcut, own, legacy, "Legacy");
        Shortcut.Create(install.StartMenuShortcut, peer, legacy, "Unrelated collision");
        var other = Path.Combine(Path.GetDirectoryName(install.StartMenuShortcut)!, "Peer.lnk");
        Shortcut.Create(other, peer, legacy, "Peer");
        install.MigrateStartMenuShortcut(legacy);
        check(Shortcut.TargetOf(install.StartMenuShortcut) == peer && Shortcut.TargetOf(install.LegacyStartMenuShortcut) == own,
            "Occupied unrelated suite shortcut is never overwritten and the legacy shortcut is retained");
        File.Delete(install.StartMenuShortcut); // fixture explicitly clears the prior collision
        File.WriteAllText(install.StartMenuShortcut, "unreadable fixture link");
        install.MigrateStartMenuShortcut(legacy);
        check(File.ReadAllText(install.StartMenuShortcut) == "unreadable fixture link" && File.Exists(install.LegacyStartMenuShortcut),
            "An unreadable same-name shortcut is retained without modification");
        File.Delete(install.StartMenuShortcut);
        Shortcut.Create(install.StartMenuShortcut, own, legacy, "Customized", arguments: "--tray");
        var customized = File.ReadAllBytes(install.StartMenuShortcut);
        install.MigrateStartMenuShortcut(legacy);
        check(File.ReadAllBytes(install.StartMenuShortcut).SequenceEqual(customized) && File.Exists(install.LegacyStartMenuShortcut),
            "An exact target with custom arguments is not treated as an installer-owned shortcut");
        File.Delete(install.StartMenuShortcut);
        install.MigrateStartMenuShortcut(legacy);
        check(Shortcut.TargetOf(install.StartMenuShortcut) == own && !File.Exists(install.LegacyStartMenuShortcut) &&
            Shortcut.TargetOf(other) == peer, "Owned flat shortcut migrates only after the suite shortcut exists; peer links are untouched");
        Shortcut.Create(install.LegacyStartMenuShortcut, peer, legacy, "Not ours, even in the same folder");
        install.CreateShortcuts(legacy, startMenu: false, desktop: false);
        check(!File.Exists(install.StartMenuShortcut) && Shortcut.TargetOf(install.LegacyStartMenuShortcut) == peer &&
            Shortcut.TargetOf(other) == peer, "Opting out deletes only shortcuts pointing at the exact LootDrop executable");
    }
}
