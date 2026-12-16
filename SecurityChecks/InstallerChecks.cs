using System.IO.Compression;
using LootDrop.Services;
using LootDrop.Views;
using Microsoft.Win32;

// 0.8.4: LootDrop Setup replaces the Inno Setup installer. These checks use redirected registry keys under
// HKCU\Software\LootDrop-Tests and folders inside the harness directory; the real Installed apps, Run and Start menu are untouched.
internal static class InstallerChecks
{
    const string TestRoot = @"Software\LootDrop-Tests\checks";

    static string Zip(string folder, params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(folder, "payload-" + Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
        return path;
    }

    static bool Refused(Action action)
    {
        try { action(); return false; }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException) { return true; }
    }

    static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LootDrop.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public static void RunCore(Action<bool, string> check, string root)
    {
        if (!OperatingSystem.IsWindows()) return;
        // Command line: old LootDrop versions pass Inno switches to a downloaded setup; they must still install silently and reopen LootDrop.
        var old = SetupOptions.Parse(new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/RELAUNCH=1" });
        check(old.Silent && old.Relaunch && old.Folder == null && old.UiTestFolder == null, "Setup accepts the Inno switches LootDrop 0.8.3 and earlier pass for in-app updates");
        var current = SetupOptions.Parse(SetupOptions.UpdateArguments.ToArray());
        check(current.Silent && current.Relaunch && MainWindow.InstallerArguments.SequenceEqual(SetupOptions.UpdateArguments), "The in-app updater and setup agree on --silent --relaunch");
        var plain = SetupOptions.Parse(Array.Empty<string>());
        check(!plain.Silent && !plain.Relaunch && plain.Payload == null, "Setup started with no switches (Explorer, DegenHub) shows its pages");
        check(SetupOptions.Parse(new[] { "/VERYSILENT", "/DIR=\"C:\\Games\\LootDrop\"" }).Folder == @"C:\Games\LootDrop" && SetupOptions.Parse(new[] { "--ui-test", "x", "--payload", "y.zip" }) is { UiTestFolder: "x", Payload: "y.zip" },
            "Setup reads /DIR=, --ui-test and --payload");
        check(SetupOptions.Parse(new[] { "--ui-test" }).UiTestFolder == null && SetupOptions.Parse(new[] { "--dir", " " }).Folder == null, "Setup ignores a switch whose value is missing");

        // Versions and wiring.
        var repo = Repo();
        string Version(string project) => System.Xml.Linq.XDocument.Load(Path.Combine(repo, project)).Descendants("Version").First().Value;
        check(Version("LootDrop.csproj") == Version(Path.Combine("Setup", "LootDrop.Setup.csproj")), "LootDrop and LootDrop Setup have the same version");
        var build = File.ReadAllText(Path.Combine(repo, "Build-Tester-Releases.ps1"));
        check(build.Contains("-p:AppZip=") && build.Contains("--ui-test") && build.Contains("StartsWith('PASS:'") && !build.Contains("ISCC", StringComparison.OrdinalIgnoreCase),
            "The release build embeds the portable ZIP in setup, runs the setup UI test and no longer needs Inno Setup");
        var project = File.ReadAllText(Path.Combine(repo, "Setup", "LootDrop.Setup.csproj"));
        check(project.Contains("LogicalName=\"LootDrop-app.zip\"") && project.Contains(@"..\Services\Installation.cs") && project.Contains(@"..\Styles\Controls.axaml") && project.Contains(@"..\Services\ThemeCatalog.cs"),
            "Setup embeds the app ZIP and links LootDrop's own install code, theme and styles");
        var setupProgram = File.ReadAllText(Path.Combine(repo, "Setup", "Program.cs"));
        check(project.Contains("Condition=\"'$(SetupTests)' == 'true'\">$(DefineConstants);SETUP_TESTS") && setupProgram.Contains("#else") &&
            setupProgram.Contains("options = options with { UiTestFolder = null, Payload = null };") && build.Contains("-p:SetupTests=true"),
            "The shipped setup has no --ui-test or --payload; only the test build the release script makes for the UI test has them");
        var manifest = File.ReadAllText(Path.Combine(repo, "Setup", "app.manifest"));
        check(manifest.Contains("level=\"asInvoker\""), "Setup runs without administrator rights (asInvoker stops installer detection from asking)");
        check(!File.Exists(Path.Combine(repo, "LootDrop-Installer.iss")), "The Inno Setup script is gone");

        Registry.CurrentUser.DeleteSubKeyTree(@"Software\LootDrop-Tests", false);
        var work = Path.Combine(root, "installer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var install = new Installation
        {
            UninstallKey = TestRoot + @"\Uninstall\LootDrop", InnoUninstallKey = TestRoot + @"\Uninstall\" + Installation.InnoAppId + "_is1",
            RunKey = TestRoot + @"\Run", StartMenuFolder = Path.Combine(work, "start"), DesktopFolder = Path.Combine(work, "desktop")
        };
        try
        {
            check(new Installation().UninstallKey == @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LootDrop" &&
                new Installation().InnoUninstallKey == @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{ED3AB605-01BD-4EE3-8BDD-5BEE14226B1F}_is1" &&
                new Installation().RunKey == @"Software\Microsoft\Windows\CurrentVersion\Run" && Installation.RunValueName == "LootDrop",
                "Setup registers under HKCU ...\\Uninstall\\LootDrop, knows the old Inno key and uses LootDrop's own Run value");
            check(Installation.ExitSuccess == 0 && Installation.ExitCancelled == 1602 && Installation.ExitFailed == 1603 && Installation.ExitNotInstalled == 1605, "Setup and --uninstall use MSI-style exit codes (1602 = cancelled)");

            // Where setup may install.
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var bad in new[] { @"C:\", local, Path.Combine(local, "Programs"), Path.Combine(local, "LootDrop"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"\\server\share\LootDrop", "//server/share/LootDrop", @"relative\LootDrop", "", "   ", @"C:\Games\Loot*Drop" })
                check(!Installation.IsSafeTarget(bad), "Setup refuses to install into " + (bad.Trim().Length == 0 ? "an empty path" : bad));
            check(Installation.IsSafeTarget(Installation.DefaultFolder) && Installation.IsSafeTarget(Path.Combine(work, "LootDrop")), "Setup installs into the default or a dedicated folder");
            var other = Path.Combine(work, "other"); Directory.CreateDirectory(other); File.WriteAllText(Path.Combine(other, "notes.txt"), "mine");
            var empty = Path.Combine(work, "empty"); Directory.CreateDirectory(empty);
            check(Installation.IsEmptyOrExistingInstall(Path.Combine(work, "missing")) && Installation.IsEmptyOrExistingInstall(empty) && !Installation.IsEmptyOrExistingInstall(other),
                "Setup accepts a new or empty folder and refuses one with unrelated files");
            check(Refused(() => Installation.InstallFiles(Zip(work, ("LootDrop.exe", "x")), other, work, null)) && File.ReadAllText(Path.Combine(other, "notes.txt")) == "mine" && Directory.GetFiles(other).Length == 1,
                "Installing into a folder with unrelated files changes nothing");

            // The payload.
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("../evil.exe", "x"), ("LootDrop.exe", "x")), work, null)), "A payload path that climbs out of the folder is refused");
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("C:/evil.exe", "x"), ("LootDrop.exe", "x")), work, null)), "A payload with a drive path is refused");
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("readme.txt", "x")), work, null)), "A payload without LootDrop.exe is refused");
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("LootDrop.exe", "x"), ("lootdrop.EXE", "y")), work, null)), "A payload with two LootDrop.exe files is refused");
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("sub/LootDrop.exe", "x")), work, null)), "LootDrop.exe must be at the payload's root");
            check(Refused(() => Installation.ExtractPayload(Zip(work, ("LootDrop.exe", "x")), work, new Version(9, 9, 9))), "A payload whose LootDrop.exe isn't setup's version is refused");

            // Fresh install.
            var folder = Path.Combine(work, "Programs", "LootDrop");
            var payload = Zip(work, ("LootDrop.exe", "build 1"), ("LootDrop-Data/README.txt", "portable marker"), ("extras/help.txt", "help"));
            var files = Installation.InstallFiles(payload, folder, work, null);
            check(File.ReadAllText(Path.Combine(folder, "LootDrop.exe")) == "build 1" && File.Exists(Path.Combine(folder, "extras", "help.txt")) && files.Count == 2,
                "Setup installs the payload's program files");
            check(!Directory.Exists(Path.Combine(folder, "LootDrop-Data")), "Setup never installs the portable ZIP's LootDrop-Data folder, so installed copies keep %LOCALAPPDATA%\\LootDrop");
            check(Installation.ReadProgramFiles(folder) is { } listed && listed.Contains("LootDrop.exe") && listed.Contains(Path.Combine("extras", "help.txt")), "Setup records the program files it installed");
            File.WriteAllText(Path.Combine(folder, "user-notes.txt"), "keep me");
            Installation.InstallFiles(Zip(work, ("LootDrop.exe", "build 2")), folder, work, null);
            check(File.ReadAllText(Path.Combine(folder, "LootDrop.exe")) == "build 2" && File.Exists(Path.Combine(folder, "extras", "help.txt")) && File.Exists(Path.Combine(folder, "user-notes.txt")) &&
                !Directory.EnumerateDirectories(folder, ".setup-backup-*").Any(), "Updating replaces program files, keeps other files and leaves no backup behind");
            var locked = Path.Combine(folder, "extras", "help.txt");
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                check(Refused(() => Installation.InstallFiles(Zip(work, ("LootDrop.exe", "build 3"), ("extras/help.txt", "new help")), folder, work, null)) &&
                    File.ReadAllText(Path.Combine(folder, "LootDrop.exe")) == "build 2", "A failed update puts the previous program files back");

            // Registration and finding the install.
            check(install.ExistingFolder() == null, "No install is found before setup registers one");
            install.Register(folder, 1234567, new Version(0, 8, 4));
            using (var key = Registry.CurrentUser.OpenSubKey(install.UninstallKey)!)
            {
                var exe = Path.Combine(folder, "LootDrop.exe");
                check(key.GetValue("DisplayName") as string == "LootDrop" && key.GetValue("DisplayVersion") as string == "0.8.4" && key.GetValue("Publisher") as string == "Degenerates Inc." &&
                    key.GetValue("InstallLocation") as string == folder && key.GetValue("DisplayIcon") as string == exe + ",0", "The Installed apps entry names LootDrop, its version, publisher, folder and icon");
                check(key.GetValue("UninstallString") as string == "\"" + exe + "\" --uninstall" && key.GetValue("QuietUninstallString") as string == "\"" + exe + "\" --uninstall --quiet" &&
                    (int)key.GetValue("NoModify")! == 1 && (int)key.GetValue("NoRepair")! == 1 && (int)key.GetValue("EstimatedSize")! == 1205, "Installed apps uninstalls with LootDrop.exe --uninstall");
            }
            check(install.ExistingFolder() == folder && !install.IsInnoInstall(folder), "Setup finds its own install");

            // Shortcuts and start with Windows.
            install.CreateShortcuts(folder, startMenu: true, desktop: true);
            check(Shortcut.TargetOf(install.StartMenuShortcut) == Path.Combine(folder, "LootDrop.exe") && File.Exists(install.DesktopShortcut), "Setup creates the Start menu and desktop shortcuts");
            install.CreateShortcuts(folder, startMenu: true, desktop: false);
            check(File.Exists(install.StartMenuShortcut) && !File.Exists(install.DesktopShortcut), "Turning a shortcut off removes it");
            install.SetStartWithWindows(folder, true);
            check(install.StartsWithWindows() && Registry.CurrentUser.OpenSubKey(install.RunKey)!.GetValue("LootDrop") as string == "\"" + Path.Combine(folder, "LootDrop.exe") + "\" --tray",
                "Start with Windows writes the same --tray command LootDrop's own setting does");

            // Uninstall keeps user files and the collection.
            check(Refused(() => install.Uninstall(other, Path.Combine(work, "trash"))) && File.Exists(Path.Combine(other, "notes.txt")), "Uninstall refuses a folder that isn't a LootDrop install");
            var trash = Path.Combine(work, "trash");
            install.Uninstall(folder, trash);
            check(!File.Exists(Path.Combine(folder, "LootDrop.exe")) && !File.Exists(Path.Combine(folder, "extras", "help.txt")) && !File.Exists(Path.Combine(folder, Installation.ManifestName)) &&
                File.ReadAllText(Path.Combine(folder, "user-notes.txt")) == "keep me", "Uninstall removes the program files and keeps files setup didn't install");
            check(install.ExistingFolder() == null && Registry.CurrentUser.OpenSubKey(install.UninstallKey) == null && !install.StartsWithWindows() && !File.Exists(install.StartMenuShortcut),
                "Uninstall removes the Installed apps entry, start with Windows and shortcuts");
            check(!Directory.Exists(Path.GetDirectoryName(install.StartMenuShortcut)) && Directory.Exists(install.StartMenuFolder),
                "Uninstall removes the Degenerate Apps Start menu folder it left empty, and nothing above it");

            // Taking over an install made by the old Inno Setup installer.
            var inno = Path.Combine(work, "Inno", "LootDrop");
            Directory.CreateDirectory(inno);
            foreach (var name in new[] { "LootDrop.exe", "unins000.exe", "unins000.dat", "notes.txt" }) File.WriteAllText(Path.Combine(inno, name), name);
            using (var key = Registry.CurrentUser.CreateSubKey(install.InnoUninstallKey))
            { key.SetValue("InstallLocation", inno + "\\"); key.SetValue("UninstallString", "\"" + Path.Combine(inno, "unins000.exe") + "\""); key.SetValue("DisplayVersion", "0.8.3"); }
            check(install.ExistingFolder() == inno && install.IsInnoInstall(inno) && install.IsInnoInstall(inno + "\\"), "Setup finds an install made by the old Inno Setup installer");
            check(Installation.IsEmptyOrExistingInstall(inno), "Setup may install over an Inno install's folder");
            Installation.InstallFiles(Zip(work, ("LootDrop.exe", "new")), inno, work, null);
            install.RemoveInnoLeftovers(inno);
            install.Register(inno, 1, new Version(0, 8, 4));
            check(!File.Exists(Path.Combine(inno, "unins000.exe")) && !File.Exists(Path.Combine(inno, "unins000.dat")) && File.Exists(Path.Combine(inno, "notes.txt")) &&
                Registry.CurrentUser.OpenSubKey(install.InnoUninstallKey) == null && install.ExistingFolder() == inno, "Setup removes the Inno uninstaller and its Installed apps entry, so LootDrop has one entry");
            using (var key = Registry.CurrentUser.CreateSubKey(install.InnoUninstallKey)) key.SetValue("InstallLocation", other);
            install.RemoveInnoLeftovers(inno);
            check(Registry.CurrentUser.OpenSubKey(install.InnoUninstallKey) != null, "An Inno entry for a different, existing folder is left alone");
            Registry.CurrentUser.DeleteSubKeyTree(install.InnoUninstallKey, false);

            // Registrations that can't be trusted are ignored.
            foreach (var location in new[] { @"\\server\share\LootDrop", "relative", Path.Combine(work, "nothing-here") })
            {
                using (var key = Registry.CurrentUser.CreateSubKey(TestRoot + @"\Bad")) key.SetValue("InstallLocation", location);
                check(Installation.RegisteredFolder(TestRoot + @"\Bad") == null, "A registration pointing at " + location + " is ignored");
            }
            install.Uninstall(inno, trash);
            check(!File.Exists(Path.Combine(inno, "LootDrop.exe")) && File.Exists(Path.Combine(inno, "notes.txt")) && install.ExistingFolder() == null, "Uninstalling a taken-over install keeps the user's own files");

            check(UninstallCommand.Requested(new[] { "--uninstall", "--quiet" }) && !UninstallCommand.Requested(new[] { "--tray" }), "LootDrop.exe recognises --uninstall");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\LootDrop-Tests", false);
        }
    }
}
