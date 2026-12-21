using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

// 0.8.3: updates as easy as RustyLlama's: daily quiet check, footer/tray Update, one-step install for installed
// and portable copies, and "Updated from X to Y".
internal static class FeatureChecks083
{
    static byte[] PortableZip(params (string Name, byte[] Bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (name, bytes) in entries) { using var e = zip.CreateEntry(name).Open(); e.Write(bytes); }
        return stream.ToArray();
    }
    static readonly byte[] NewExe = "new LootDrop build"u8.ToArray();
    static readonly byte[] OldExe = "old LootDrop build"u8.ToArray();
    static string Zip(string folder, byte[] bytes) { var p = Path.Combine(folder, "update-" + Guid.NewGuid().ToString("N") + ".zip"); File.WriteAllBytes(p, bytes); return p; }
    static string CopyFolder(string root, string name) { var f = Path.Combine(root, name); Directory.CreateDirectory(f); File.WriteAllBytes(Path.Combine(f, "LootDrop.exe"), OldExe); return f; }
    static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static readonly Func<string, Version?> Nine = _ => new Version(9, 0, 0, 0);

    public static void RunCore(Action<bool, string> check, string root)
    {
        var now = new DateTime(2026, 12, 3, 18, 45, 0, DateTimeKind.Utc);
        check(MainWindow.AutomaticCheckDue(true, null, now) && !MainWindow.AutomaticCheckDue(true, now.AddHours(-3), now) && MainWindow.AutomaticCheckDue(true, now.AddHours(-21), now) && !MainWindow.AutomaticCheckDue(false, null, now) && MainWindow.AutomaticCheckDue(true, now.AddDays(2), now), "The quiet update check runs about once a day, only when on, and isn't stuck by a clock change");
        check(MainWindow.AutomaticCheckPoll <= TimeSpan.FromHours(1) && MainWindow.AutomaticRetryDue(0, null, now) && !MainWindow.AutomaticRetryDue(1, now.AddMinutes(-30), now) &&
            MainWindow.AutomaticRetryDue(1, now.AddHours(-1), now) && !MainWindow.AutomaticRetryDue(3, now.AddHours(-3), now) && MainWindow.AutomaticRetryDue(3, now.AddHours(-4), now) &&
            MainWindow.AutomaticRetryDelay(50) == MainWindow.AutomaticCheckInterval && MainWindow.AutomaticRetryDue(2, now.AddHours(5), now),
            "A running copy looks for a due update check every hour and retries a failed one after 1, 2, 4… hours, never longer than a day");
        var defaults = new LibraryState();
        check(!defaults.IncludePrereleases && defaults.CheckUpdatesAutomatically && defaults.LastUpdateCheckUtc == null && defaults.UpdatingTo == "", "Stable updates and the daily check are on by default; tester prereleases are opt-in");
        var oldDefault = JsonSerializer.Deserialize<LibraryState>("{\"IncludePrereleases\":true}"u8)!;
        check(oldDefault.UpdateChannelVersion == 0 && MainWindow.MoveToStableChannel(oldDefault) && !oldDefault.IncludePrereleases &&
            oldDefault.UpdateChannelVersion == MainWindow.CurrentUpdateChannelVersion && !MainWindow.MoveToStableChannel(oldDefault),
            "A library saved on the old tester default moves to stable releases once, and says so once");
        var optedIn = new LibraryState { IncludePrereleases = true, UpdateChannelVersion = MainWindow.CurrentUpdateChannelVersion };
        check(!MainWindow.MoveToStableChannel(optedIn) && optedIn.IncludePrereleases, "A tester channel chosen after the move is kept");
        var alreadyStable = JsonSerializer.Deserialize<LibraryState>("{\"IncludePrereleases\":false}"u8)!;
        check(!MainWindow.MoveToStableChannel(alreadyStable) && !alreadyStable.IncludePrereleases && alreadyStable.UpdateChannelVersion == MainWindow.CurrentUpdateChannelVersion,
            "A library already on stable releases is marked without a notice");

        var work = Path.Combine(root, "portable-update"); Directory.CreateDirectory(work);
        var copy = CopyFolder(work, "ok");
        PortableUpdater.Apply(Zip(work, PortableZip(("LootDrop.exe", NewExe), ("LootDrop-Data/README.txt", "x"u8.ToArray()))), copy, new Version(9, 0, 0), Nine);
        check(File.ReadAllBytes(Path.Combine(copy, "LootDrop.exe")).SequenceEqual(NewExe) && File.ReadAllBytes(Path.Combine(copy, "LootDrop.exe.previous")).SequenceEqual(OldExe) && !Directory.Exists(Path.Combine(copy, "LootDrop-Data")) && Directory.GetFiles(copy).Length == 2, "A portable update swaps in the new LootDrop.exe, keeps the old one as .previous and touches nothing else");
        check(PortableUpdater.RestorePrevious(copy) && File.ReadAllBytes(Path.Combine(copy, "LootDrop.exe")).SequenceEqual(OldExe) && !File.Exists(Path.Combine(copy, "LootDrop.exe.previous")), "The previous version can be put back");

        void Refused(string name, byte[] zip, Func<string, Version?> version, string what)
        {
            var folder = CopyFolder(work, name); var threw = false;
            try { PortableUpdater.Apply(Zip(work, zip), folder, new Version(9, 0, 0), version); } catch (InvalidDataException) { threw = true; }
            check(threw && File.ReadAllBytes(Path.Combine(folder, "LootDrop.exe")).SequenceEqual(OldExe) && Directory.GetFiles(folder).Length == 1, what);
        }
        Refused("wrong-version", PortableZip(("LootDrop.exe", NewExe)), _ => new Version(8, 9, 9), "An update whose LootDrop.exe is the wrong version changes nothing");
        Refused("no-version", PortableZip(("LootDrop.exe", NewExe)), _ => null, "An update without a readable version changes nothing");
        Refused("missing", PortableZip(("Other.exe", NewExe)), Nine, "A package without LootDrop.exe changes nothing");
        Refused("nested", PortableZip(("evil/LootDrop.exe", NewExe)), Nine, "LootDrop.exe must be at the top of the package, not in a subfolder");
        Refused("twice", PortableZip(("LootDrop.exe", NewExe), ("lootdrop.EXE", NewExe)), Nine, "A package with two LootDrop.exe entries changes nothing");
        Refused("empty", PortableZip(("LootDrop.exe", Array.Empty<byte>())), Nine, "An empty LootDrop.exe changes nothing");

        check(PortableUpdater.WhyNot(copy, Path.Combine(copy, "Renamed.exe")) != null && PortableUpdater.WhyNot(copy, Path.Combine(work, "ok2", "LootDrop.exe")) != null && PortableUpdater.WhyNot(copy, Path.Combine(copy, "LootDrop.exe")) == null, "Only a copy running as LootDrop.exe from its own writable folder updates itself");
        File.WriteAllBytes(Path.Combine(copy, "LootDrop.exe.update-abc"), NewExe); File.WriteAllBytes(Path.Combine(copy, "LootDrop.exe.failed-abc"), NewExe); File.WriteAllBytes(Path.Combine(copy, "LootDrop.exe.previous"), OldExe);
        PortableUpdater.CleanUp(copy);
        check(Directory.GetFiles(copy).Select(Path.GetFileName).OrderBy(n => n).SequenceEqual(new[] { "LootDrop.exe", "LootDrop.exe.previous" }), "Leftovers from an interrupted update are cleaned up, but never the previous version");
        var data = Path.Combine(work, "data"); var downloads = Path.Combine(data, "Updates");
        Directory.CreateDirectory(Path.Combine(downloads, "earlier")); File.WriteAllBytes(Path.Combine(downloads, "earlier", "LootDrop-v2-9.0.0-Setup.exe"), NewExe);
        MainWindow.DeleteDownloadedUpdates(data); MainWindow.DeleteDownloadedUpdates(Path.Combine(work, "no-data-yet"));
        check(Directory.Exists(downloads) && !Directory.EnumerateFileSystemEntries(downloads).Any(), "Installers and ZIPs that earlier updates downloaded are deleted at the next start");
        check(PortableUpdater.AfterUpdateProcess(new[] { "--after-update", "4242" }) == 4242 && PortableUpdater.AfterUpdateProcess(new[] { "--after-update", "x" }) == null && PortableUpdater.AfterUpdateProcess(new[] { "--tray" }) == null && PortableUpdater.AfterUpdateProcess(new[] { "--after-update" }) == null, "The restarted copy reads which process to wait for, and ignores anything else");
        var waited = Stopwatch.StartNew(); PortableUpdater.WaitForExit(int.MaxValue - 7);
        check(waited.Elapsed < TimeSpan.FromSeconds(5), "Waiting for an old copy that already exited returns at once");
        var program = File.ReadAllText(Path.Combine(FindRepo(), "Program.cs"));
        check(program.IndexOf("WaitForExit", StringComparison.Ordinal) is > 0 and var w && w < program.IndexOf("SingleInstance.TryAcquire", StringComparison.Ordinal), "The restarted copy waits for the old one before taking the single-instance lock");
    }

    static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LootDrop.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException();
    }

    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t) => Task.FromResult(TestSigning.Respond(r) ?? reply(r)); }

    public static void RunWindow(Action<bool, string> check, string root, bool screenshots)
    {
        var zip = PortableZip(("LootDrop.exe", NewExe), ("LootDrop-Data/README.txt", "x"u8.ToArray()));
        var setup = "fake installer"u8.ToArray();
        object Asset(string name, byte[] bytes) => new { name, state = "uploaded", size = bytes.Length, digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), browser_download_url = "https://github.com/" + UpdateService.Repository + "/releases/download/v9.0.0/" + name };
        var json = JsonSerializer.SerializeToUtf8Bytes(new[] { new { tag_name = "v9.0.0", prerelease = false, draft = false, html_url = UpdateService.ReleasesUrl + "/tag/v9.0.0", body = "Synthetic notes.", assets = new[] { Asset("LootDrop-v2-9.0.0-Setup.exe", setup), Asset("LootDrop-v2-9.0.0-Portable-win-x64.zip", zip) }.Concat(TestSigning.Assets("v9.0.0", TestSigning.SumsFor(("LootDrop-v2-9.0.0-Setup.exe", Hex(setup)), ("LootDrop-v2-9.0.0-Portable-win-x64.zip", Hex(zip))))).ToArray() } });
        var requests = new List<string>();
        var client = new HttpClient(new Handler(r =>
        {
            requests.Add(r.RequestUri!.AbsolutePath);
            var body = r.RequestUri.AbsolutePath.EndsWith(".zip") ? zip : r.RequestUri.AbsolutePath.EndsWith(".exe") ? setup : json;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }));
        void Settle() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }

        MainWindow Open(string name, bool installed, out LocalLibraryService library, out string folder, List<System.Diagnostics.ProcessStartInfo> started)
        {
            library = new LocalLibraryService(Path.Combine(root, name));
            folder = CopyFolder(root, name + "-app");
            var window = new MainWindow(library, false, updateService: TestSigning.Service(client));
            void Set(string p, object? v) => typeof(MainWindow).GetProperty(p, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, v);
            Set("AppFolder", folder); Set("AppExePath", Path.Combine(folder, "LootDrop.exe")); Set("InstalledCopyOverride", installed);
            Set("PortableVersionReader", Nine); Set("ConfirmInstallOverride", (Func<UpdateRelease, UpdateAsset, Task<bool>>)((_, _) => Task.FromResult(true)));
            Set("StartAndExitOverride", (Action<System.Diagnostics.ProcessStartInfo>)(s => started.Add(s)));
            window.Show(); Settle();
            return window;
        }
        Task Install(MainWindow w) => (Task)typeof(MainWindow).GetMethod("InstallUpdateAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null)!;

        // Portable copy
        var started = new List<System.Diagnostics.ProcessStartInfo>();
        var window = Open("update-portable", false, out var library, out var folder, started);
        var probes = 0;
        Func<string, string?, string?> probe = (dir, exe) => { probes++; return PortableUpdater.WhyNot(dir, exe); };
        typeof(MainWindow).GetProperty("PortableUpdateProbe", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, probe);
        check(requests.Count == 0 && !window.FindControl<Button>("NavUpdateButton")!.IsVisible, "No update request without a check, and no Update button before one is found");
        TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
        check(probes == 1, "A signed pending update probes the portable destination once for display");
        var footer = window.FindControl<Button>("NavUpdateButton")!;
        check(footer.IsVisible && (footer.Content as string ?? "").Contains("v9.0.0") && window.LastUpdateNotice == "LootDrop v9.0.0 is available" && library.Load().LastUpdateCheckUtc != null, "A found update shows an Update button in the footer, an announcement, and records the check");
        check(window.FindControl<Button>("InstallUpdateButton")!.IsEnabled && (window.FindControl<TextBlock>("InstallUpdateNote")!.Text ?? "").Contains("replaces LootDrop.exe"), "A writable portable copy can install the update itself");
        if (screenshots) { using var frame = window.CaptureRenderedFrame(); frame!.Save(Path.Combine(AppContext.BaseDirectory, "theme-screenshots", "Update-0.8.3.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        TestSigning.Wait(Install(window)); Settle();
        check(probes >= 2, "Install revalidates portable eligibility rather than trusting prior display");
        check(File.ReadAllBytes(Path.Combine(folder, "LootDrop.exe")).SequenceEqual(NewExe) && File.Exists(Path.Combine(folder, "LootDrop.exe.previous")), "Install update replaces this portable copy's LootDrop.exe after verifying the download");
        check(started.Count == 1 && started[0].FileName == Path.Combine(folder, "LootDrop.exe") && started[0].ArgumentList.SequenceEqual(new[] { "--after-update", Environment.ProcessId.ToString() }) && !started[0].UseShellExecute, "Then it restarts the new LootDrop.exe, telling it to wait for this copy");
        var saved = library.Load();
        check(saved.UpdatingFrom == UpdateService.CurrentVersionText && saved.UpdatingTo == "9.0.0", "The versions are remembered so the restarted copy can report the result");
        window.AllowExit(); window.Close(); Settle();

        // Installed copy
        started.Clear();
        window = Open("update-installed", true, out library, out folder, started);
        TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
        TestSigning.Wait(Install(window)); Settle();
        check(started.Count == 1 && started[0].FileName.EndsWith("LootDrop-v2-9.0.0-Setup.exe") && started[0].ArgumentList.SequenceEqual(MainWindow.InstallerArguments.Concat(new[] { "--dir", Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) })) && File.ReadAllBytes(started[0].FileName).SequenceEqual(setup) && File.ReadAllBytes(Path.Combine(folder, "LootDrop.exe")).SequenceEqual(OldExe), "The installed copy runs the verified installer with the fixed switches and its own folder, and never touches program files itself");
        check(SetupOptions.Parse(started[0].ArgumentList.ToArray()) is { Silent: true, Relaunch: true } options && options.Folder == Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), "Setup reads the updater's folder, so it updates this copy even without an Installed apps entry");
        window.AllowExit(); window.Close(); Settle();

        // A verified package is not enough: library persistence must finish before either handoff.
        foreach (bool installed in new[] { false, true })
        {
            started.Clear();
            window = Open(installed ? "update-save-blocked-installed" : "update-save-blocked-portable",
                installed, out library, out folder, started);
            TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
            var data = library.DataDirectory;
            var file = Path.Combine(data, "library.json");
            var original = File.ReadAllBytes(file);
            File.Move(file, file + ".audit-keep");
            Directory.CreateDirectory(file); // an atomic save cannot replace a directory
            TestSigning.Wait(Install(window)); Settle();
            check(started.Count == 0 && File.ReadAllBytes(Path.Combine(folder, "LootDrop.exe")).SequenceEqual(OldExe) &&
                !File.Exists(Path.Combine(folder, "LootDrop.exe.previous")) && File.ReadAllBytes(file + ".audit-keep").SequenceEqual(original) &&
                (window.FindControl<TextBlock>("UpdateStatusText")!.Text ?? "").Contains("library could not be saved"),
                "A save failure prevents " + (installed ? "installer handoff" : "portable replacement"));
            Directory.Delete(file);
            File.Move(file + ".audit-keep", file);
            window.AllowExit(); window.Close(); Settle();
        }

        foreach (bool canRestore in new[] { true, false })
        {
            window = Open(canRestore ? "update-rollback-confirmed" : "update-rollback-uncertain",
                false, out library, out var rollbackFolder, started);
            typeof(MainWindow).GetProperty("StartAndExitOverride", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(window, (Action<System.Diagnostics.ProcessStartInfo>)(_ =>
                {
                    if (!canRestore)
                        File.Move(Path.Combine(rollbackFolder, PortableUpdater.PreviousName),
                            Path.Combine(rollbackFolder, "audit-detached-previous.exe"));
                    throw new IOException("Synthetic start failure.");
                }));
            TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
            TestSigning.Wait(Install(window)); Settle();
            var status = window.FindControl<TextBlock>("UpdateStatusText")!.Text ?? "";
            check(status.Contains(canRestore ? "was restored" : "could not be confirmed") &&
                File.ReadAllBytes(Path.Combine(rollbackFolder, "LootDrop.exe")).SequenceEqual(canRestore ? OldExe : NewExe),
                canRestore ? "Rollback success is reported only after the old executable is restored" :
                    "A failed rollback reports uncertainty rather than claiming nothing changed");
            window.AllowExit(); window.Close(); Settle();
        }

        // After the restart
        var after = new LocalLibraryService(Path.Combine(root, "update-after"));
        after.Save(new LibraryState { UpdatingFrom = "0.8.2", UpdatingTo = UpdateService.CurrentVersionText });
        window = new MainWindow(after, false); window.Show(); Settle();
        check((window.FindControl<TextBlock>("UpdateStatusText")!.Text ?? "").StartsWith("Updated from 0.8.2 to " + UpdateService.CurrentVersionText) && after.Load().UpdatingTo == "", "After an update LootDrop says what it updated from and to, once");
        window.AllowExit(); window.Close(); Settle();
        after.Save(new LibraryState { UpdatingFrom = UpdateService.CurrentVersionText, UpdatingTo = "9.0.0" });
        window = new MainWindow(after, false); window.Show(); Settle();
        check((window.FindControl<TextBlock>("UpdateStatusText")!.Text ?? "").Contains("didn't finish"), "If the update didn't take, LootDrop says so instead of claiming success");
        window.AllowExit(); window.Close(); Settle();

        // Integrity failure on a portable copy
        started.Clear();
        var bad = new HttpClient(new Handler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(r.RequestUri!.AbsolutePath.EndsWith(".zip") ? zip.Take(zip.Length - 1).Append((byte)(zip[^1] ^ 0xFF)).ToArray() : json) }));
        var badLibrary = new LocalLibraryService(Path.Combine(root, "update-bad"));
        var badFolder = CopyFolder(root, "update-bad-app");
        window = new MainWindow(badLibrary, false, updateService: TestSigning.Service(bad));
        foreach (var (p, v) in new (string, object?)[] { ("AppFolder", badFolder), ("AppExePath", Path.Combine(badFolder, "LootDrop.exe")), ("InstalledCopyOverride", false), ("PortableVersionReader", Nine), ("ConfirmInstallOverride", (Func<UpdateRelease, UpdateAsset, Task<bool>>)((_, _) => Task.FromResult(true))), ("StartAndExitOverride", (Action<System.Diagnostics.ProcessStartInfo>)(s => started.Add(s))) })
            typeof(MainWindow).GetProperty(p, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, v);
        window.Show(); Settle();
        TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
        TestSigning.Wait(Install(window)); Settle();
        check(started.Count == 0 && File.ReadAllBytes(Path.Combine(badFolder, "LootDrop.exe")).SequenceEqual(OldExe) && (window.FindControl<TextBlock>("UpdateStatusText")!.Text ?? "").Contains("not installed") && badLibrary.Load().UpdatingTo == "", "A download that fails its SHA-256 check installs nothing and restarts nothing");
        window.AllowExit(); window.Close(); Settle();

        // An unsigned release is shown but can't be installed from inside LootDrop.
        var unsignedName = "LootDrop-v2-9.0.1-Setup.exe";
        var unsignedJson = JsonSerializer.SerializeToUtf8Bytes(new[] { new { tag_name = "v9.0.1", prerelease = false, draft = false, html_url = UpdateService.ReleasesUrl + "/tag/v9.0.1", body = "Synthetic notes.",
            assets = new[] { new { name = unsignedName, state = "uploaded", size = setup.Length, digest = "sha256:" + Hex(setup), browser_download_url = "https://github.com/" + UpdateService.Repository + "/releases/download/v9.0.1/" + unsignedName } } } });
        var unsignedRequests = 0;
        var unsignedClient = new HttpClient(new Handler(r => { if (!r.RequestUri!.AbsolutePath.Contains("/releases/download/")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(unsignedJson) }; unsignedRequests++; return new HttpResponseMessage(HttpStatusCode.NotFound); }));
        started.Clear();
        window = Open("update-unsigned", true, out _, out _, started);
        typeof(MainWindow).GetField("_updateService", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, TestSigning.Service(unsignedClient));
        TestSigning.Wait(window.CheckForUpdatesAsync()); Settle();
        TestSigning.Wait(Install(window)); Settle();
        check(!window.FindControl<Button>("InstallUpdateButton")!.IsEnabled && (window.FindControl<TextBlock>("InstallUpdateNote")!.Text ?? "").Contains("signed checksums are missing") && !window.FindControl<Button>("DownloadUpdateButton")!.IsEnabled && started.Count == 0 && unsignedRequests == 0,
            "An unsigned release can't be installed in the app, says why, and nothing is downloaded or started");
        window.AllowExit(); window.Close(); Settle();
    }
}
