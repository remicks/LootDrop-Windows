using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;
using System.Reflection;

// 0.8.0: features ported from RMPCS and RustyLlama.
internal static class FeatureChecks080
{
    public static void RunCore(Action<bool,string> check, string root)
    {
        // Portable data folder
        var plain=Path.Combine(root,"portable-plain"); Directory.CreateDirectory(plain);
        check(AppPaths.Resolve(plain)==(AppPaths.LocalDataRoot,false),"A copy without a LootDrop-Data folder uses the normal per-user data folder");
        var portable=Path.Combine(root,"portable-copy"); Directory.CreateDirectory(Path.Combine(portable,AppPaths.PortableFolderName));
        var resolved=AppPaths.Resolve(portable);
        check(resolved.Portable && resolved.Root==Path.Combine(Path.GetFullPath(portable),AppPaths.PortableFolderName) && !Directory.EnumerateFiles(resolved.Root).Any(),"A writable LootDrop-Data folder switches on portable data and the write test leaves nothing behind");
        var invalid = Path.Combine(root, "portable-invalid"); Directory.CreateDirectory(invalid);
        File.WriteAllText(Path.Combine(invalid, AppPaths.PortableFolderName), "keep me");
        bool refused = false;
        try { AppPaths.Resolve(invalid); } catch (IOException) { refused = true; }
        check(refused && File.ReadAllText(Path.Combine(invalid, AppPaths.PortableFolderName)) == "keep me",
            "An existing unusable portable data marker stops startup instead of opening the installed library");
        if (OperatingSystem.IsLinux())
        {
            var linked = Path.Combine(root, "portable-linked"); Directory.CreateDirectory(linked);
            Directory.CreateSymbolicLink(Path.Combine(linked, AppPaths.PortableFolderName), resolved.Root);
            refused = false;
            try { AppPaths.Resolve(linked); } catch (IOException) { refused = true; }
            check(refused, "A linked portable marker must never redirect the collection");
        }
        var local=Path.Combine(root,"fake-localappdata");
        check(AppPaths.IsInstalledCopy(Path.Combine(local,"Programs","LootDrop")+"\\",local) && AppPaths.IsInstalledCopy(Path.Combine(local,"Degenerate Apps","LootDrop"),local) && !AppPaths.IsInstalledCopy(portable,local),"Legacy and current per-user defaults count as installed; portable remains separate");

        var source=Path.Combine(root,"migrate-source"); var target=Path.Combine(root,"migrate-target");
        Directory.CreateDirectory(Path.Combine(source,"Backgrounds")); Directory.CreateDirectory(target);
        var wallpaper=Path.Combine(source,"Backgrounds","theme-background-1.png"); File.WriteAllBytes(wallpaper,new byte[]{1,2,3});
        new LocalLibraryService(source).Save(new LibraryState { ThemeBackgroundPath=wallpaper, WindowPixelWidth=1400, WindowPixelHeight=900, Games=new(){ new SavedGame{Id=9,Title="Carried over",IsWishlisted=true} } });
        check(PortableMigration.ShouldOffer(true,target,source) && !PortableMigration.ShouldOffer(false,target,source) && !PortableMigration.ShouldOffer(true,source,source),"A new portable copy offers to bring an existing collection, and only then");
        PortableMigration.Copy(source,target);
        var copied=new LocalLibraryService(target).Load();
        check(copied.Games.Single().Title=="Carried over" && copied.SetupCompleted==true && copied.WindowPixelWidth==0,"Portable copy brings the collection, skips setup and leaves window placement behind");
        check(copied.ThemeBackgroundPath==Path.Combine(target,"Backgrounds","theme-background-1.png") && File.Exists(copied.ThemeBackgroundPath) && File.Exists(wallpaper),"Portable copy moves the wallpaper path into its own folder and keeps the original");

        // Single instance
        var instanceRoot=Path.Combine(root,"instance-"+Guid.NewGuid().ToString("N"));
        var first=SingleInstance.TryAcquire(instanceRoot);
        check(first!=null && OnOtherThread(()=>SingleInstance.TryAcquire(instanceRoot))==null,"A second LootDrop for the same data folder is refused");
        using(var shown=new ManualResetEventSlim())
        {
            first!.ListenForShowRequests(shown.Set);
            check(OnOtherThread(()=>SingleInstance.SignalExisting(instanceRoot)) && shown.Wait(5000),"The second launch asks the running copy to show itself");
        }
        check(SingleInstance.TryAcquire(Path.Combine(root,"other-"+Guid.NewGuid().ToString("N"))) is { } other && OnOtherThread(()=>{other.Dispose();return true;}),"A different data folder (portable copy) can run alongside");
        first.Dispose();
        check(OnOtherThread(()=>{using var again=SingleInstance.TryAcquire(instanceRoot);return again!=null;}),"After LootDrop exits a new launch can start normally");
        check(!SingleInstance.BaseName(@"C:\Users\Someone\Secret").Contains("Someone",StringComparison.OrdinalIgnoreCase) && SingleInstance.BaseName("a")==SingleInstance.BaseName("A"),"Instance names never contain the data path and ignore case");

        // An uninstall shares exactly the same mutex but never creates/listens to the show event.
        var removalRoot = Path.Combine(root, "removal-" + Guid.NewGuid().ToString("N"));
        using (var launch = SingleInstance.TryAcquire(removalRoot))
        {
            check(launch != null && OnOtherThread(() => InstanceLease.TryAcquire(removalRoot)) == null,
                "Uninstall cannot take the lease while the app owns the data folder");
        }
        using (var removal = InstanceLease.TryAcquire(removalRoot))
        {
            check(removal != null && OnOtherThread(() => SingleInstance.TryAcquire(removalRoot)) == null,
                "App startup cannot pass the uninstall lease");
            check(OnOtherThread(() => InstanceLease.TryAcquire(removalRoot)) == null,
                "Concurrent uninstall cannot pass the same lease");
            check(!SingleInstance.SignalExisting(removalRoot), "Uninstall does not create a show-request event");
            check(OnOtherThread(() => { using var mutex = new Mutex(false, SingleInstance.BaseName(removalRoot)); return !mutex.WaitOne(0); }),
                "Uninstall still owns the original named mutex");
        }
        check(OnOtherThread(() => { using var launch = SingleInstance.TryAcquire(removalRoot); return launch != null; }),
            "After uninstall releases its lease, startup can acquire the same mutex");
        Mutex? abandoned = null;
        var holder = new Thread(() => abandoned = new Mutex(true, SingleInstance.BaseName(removalRoot)));
        holder.Start();
        holder.Join();
        using (abandoned)
        using (var recovered = InstanceLease.TryAcquire(removalRoot))
            check(recovered != null && OnOtherThread(() => SingleInstance.TryAcquire(removalRoot)) == null,
                "Uninstall recovers an abandoned named mutex without releasing the guard early");

        // Problem reports
        var reports=Path.Combine(root,"reports"); ProblemReporter.Initialize(reports);
        var report=ProblemReporter.Record("Unexpected error",new InvalidOperationException("fixture failure"));
        var text=report==null?"":File.ReadAllText(report);
        check(text.Contains("Kind: Unexpected error") && text.Contains("fixture failure") && text.Contains("Version: "+UpdateService.CurrentVersionText),"A problem report records the kind, error and version");
        for(var i=0;i<25;i++) ProblemReporter.Record("Flood "+i);
        check(File.ReadAllText(ProblemReporter.List()[0].FullName).Contains("Flood 24"),"Reports written in the same millisecond stay in order, newest first");
        check(ProblemReporter.List().Count==ProblemReporter.MaxReports,"Only the 20 newest problem reports are kept");
        check(ProblemReporter.Record("bad\u0007kind")!=null && File.ReadAllText(ProblemReporter.List()[0].FullName).Contains("Kind: bad kind"),"Control characters are removed from reports");
        check(ProblemReporter.DeleteAll()==ProblemReporter.MaxReports && ProblemReporter.List().Count==0,"Delete reports removes every saved report");

        // Activity log
        var activity=new ActivityLogService(Path.Combine(root,"activity"));
        for(var i=0;i<105;i++) activity.Add(new RefreshActivity{StartedUtc=new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc).AddMinutes(i),Trigger="Automatic",Offers=i,Feeds=new(){new FeedResult{Name="GamerPower",Ok=true,Offers=i}}});
        var entries=activity.Load();
        check(entries.Count==ActivityLogService.MaxEntries && entries[0].Offers==104,"The activity log keeps the 100 newest refreshes, newest first");
        var line=new RefreshActivity{StartedUtc=DateTime.UtcNow,Trigger="Manual",Offers=5,NewOffers=2,Feeds=new(){new FeedResult{Name="Epic Games",Ok=true,Offers=3},new FeedResult{Name="CheapShark",Error="timed out"}}}.Summary;
        check(line.Contains("Manual") && line.Contains("2 new") && line.Contains("Epic Games 3") && line.Contains("CheapShark failed (timed out)"),"Activity lines show trigger, new offers and each feed's result");
        File.WriteAllText(Path.Combine(root,"activity","refresh-activity.json"),"{broken");
        check(activity.Load().Count==0,"An unreadable activity log starts again instead of failing");

        // Shortcut, notifications, tray
        check(GlobalHotkey.Resolve("unknown").Text=="Ctrl+Alt+D" && GlobalHotkey.Resolve("none").VirtualKey==0,"Unknown shortcuts fall back to Ctrl+Alt+D and None turns it off");
        check(GlobalHotkey.Choices.Select(c=>c.Text).Distinct().Count()==GlobalHotkey.Choices.Count && GlobalHotkey.Choices.All(c=>c.Text is not ("Ctrl+Alt+L" or "Ctrl+Alt+O")) && GlobalHotkey.Choices.Skip(1).All(c=>(c.Modifiers&0x3)!=0),"Shortcut choices avoid RustyLlama's and RMPCS's and always use Ctrl or Alt");
        check(QuietTime.ShouldNotify(5) && new[]{1,2,3,4,6,7}.All(s=>!QuietTime.ShouldNotify(s)),"Notifications wait while a full-screen game, presentation or quiet time is running");
        check(NotificationWindow.Headline(1)=="1 new free game" && NotificationWindow.Body(new[]{"A","B","C","D"},6)=="A\nB\nC\n+3 more","Notification text names up to three games and counts the rest");
        var none=Array.Empty<string>();
        check(TrayStatus.For(false,0,none,true)==TrayLook.Paused && TrayStatus.For(false,0,new[]{"Epic Games"},true)==TrayLook.FeedProblem && TrayStatus.Tip(false,0,none,true)=="LootDrop • Auto-refresh paused","A pause shows in the tray without hiding a feed problem");
        check(MainWindow.InstallerArguments.SequenceEqual(new[]{"--silent","--relaunch"}),"In-app installs use fixed setup switches that reopen LootDrop afterwards");
        var setup=File.ReadAllText(Path.Combine(FindRepo(),"Setup","SetupWindow.cs"));
        check(setup.Contains("if (installed && options.Relaunch) Launch(installedFolder, showAfterSetup: true);") && setup.Contains("if (!installed) ReopenPrevious();"),"Setup reopens LootDrop only when asked with --relaunch: the new version after an install, the copy that's still there after a failed update");
        var build=File.ReadAllText(Path.Combine(FindRepo(),"Build-Tester-Releases.ps1"));
        check(build.Contains("'LootDrop-Data/README.txt'") && build.IndexOf("LootDrop-Data",StringComparison.Ordinal)>build.IndexOf("CreateFromDirectory",StringComparison.Ordinal),"Only the portable ZIP gets the LootDrop-Data folder");

        var defaults=new LibraryState();
        check(defaults.AutoRefreshMinutes==20 && !defaults.AutoRefreshPaused && defaults.NotifyNewOffers && defaults.ShowHotkey=="Ctrl+Alt+D" && defaults.SetupCompleted==null,"New 0.8.0 options default sensibly and older libraries skip setup");
    }

    // A real thread: a blocked Task can run inline on the waiting thread, which already owns the mutex.
    private static T OnOtherThread<T>(Func<T> work){T result=default!;Exception? error=null;var t=new Thread(()=>{try{result=work();}catch(Exception ex){error=ex;}});t.Start();t.Join();if(error!=null)throw error;return result;}

    private static string FindRepo()
    {
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(dir!=null && !File.Exists(Path.Combine(dir.FullName,"LootDrop.csproj"))) dir=dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    public static void RunTrayWindow(Action<bool, string> check, string root)
    {
        if (OperatingSystem.IsWindows())
        {
            const string exe = @"C:\Test Data\LootDrop.exe";
            var visible = Installation.StartupCommand(exe, false);
            var hidden = Installation.StartupCommand(exe, true);
            check(visible == $"\"{exe}\"" && hidden == visible + " --tray", "Startup mode controls only the fixed --tray argument");
            check(Installation.RegisteredTrayMode(visible, exe) == false && Installation.RegisteredTrayMode(hidden, exe) == true &&
                Installation.RegisteredTrayMode(null, exe) == null && Installation.RegisteredTrayMode(hidden, @"C:\Other\LootDrop.exe") == null,
                "Recognizes both per-user launch modes without confusing a different install for this one");
            check(Installation.StartupCommand(@"C:\dotnet.exe", false, @"C:\Test Data\LootDrop.dll") == "\"C:\\dotnet.exe\" \"C:\\Test Data\\LootDrop.dll\"", "Hosted launch still quotes its assembly when opening visibly");
        }
        var library = new LocalLibraryService(root);
        check(SingleInstance.ShouldShowExisting(Array.Empty<string>()) && !SingleInstance.ShouldShowExisting(new[] { "--TrAy" }) &&
            SingleInstance.ShouldShowExisting(new[] { "--after-update", "123" }) &&
            !SingleInstance.ShouldShowExisting(new[] { "--after-update", "123", "--tray" }),
            "Only an explicit tray launch leaves an already-running copy alone, including after the update wait");
        library.Save(new LibraryState { StartWithWindows = false, StartInTray = false });
        var manual = new MainWindow(library, false, launchArguments: new[] { "--tray" });
        manual.Show(); Dispatcher.UIThread.RunJobs();
        check(!manual.IsVisible, "A fresh manual --tray launch hides the window even with both startup options off");
        manual.RestoreFromTray(); Dispatcher.UIThread.RunJobs();
        check(manual.IsVisible, "The manually tray-started window can be opened normally");
        manual.AllowExit(); manual.Close(); Dispatcher.UIThread.RunJobs();
        library.Save(new LibraryState());
        var window = new MainWindow(library, false, launchArguments: Array.Empty<string>());
        window.Show(); Dispatcher.UIThread.RunJobs();
        check(window.IsVisible, "An ordinary launch opens the app");
        window.ToggleFromTray(); check(!window.IsVisible, "One tray click hides a visible window without requiring focus");
        window.ToggleFromTray(); check(window.IsVisible, "One tray click opens a hidden window");
        var dialog = new Window();
        _ = dialog.ShowDialog(window); Dispatcher.UIThread.RunJobs();
        window.HideFromTray(); check(window.IsVisible && dialog.IsVisible, "Tray Hide does not hide a window with an open dialog");
        dialog.Close(); Dispatcher.UIThread.RunJobs();
        window.HideFromTray(); check(!window.IsVisible, "Explicit tray Hide hides the window");
        window.OpenSettingsFromTray(); Dispatcher.UIThread.RunJobs();
        check(window.IsVisible, "Tray Settings reopens the window");
        var enabled = window.FindControl<CheckBox>("StartWithWindowsCheck")!;
        var inTray = window.FindControl<CheckBox>("StartInTrayCheck")!;
        check(enabled.IsChecked == false && inTray.IsChecked == false, "Startup and starting hidden both default to off");
        inTray.IsChecked = true; Dispatcher.UIThread.RunJobs();
        check(library.Load().StartInTray && !library.Load().StartWithWindows, "Selecting tray mode persists without opting in to Windows startup");
        window.AllowExit(); window.Close(); Dispatcher.UIThread.RunJobs();
        var fresh = new MainWindow(library, false, launchArguments: Array.Empty<string>());
        fresh.Show(); Dispatcher.UIThread.RunJobs();
        check(!fresh.IsVisible, "A fresh ordinary launch follows the saved tray preference while Windows startup is off");
        fresh.RestoreFromTray(); Dispatcher.UIThread.RunJobs();
        fresh.FindControl<CheckBox>("StartWithWindowsCheck")!.IsChecked = true; Dispatcher.UIThread.RunJobs();
        check(library.Load().StartWithWindows && library.Load().StartInTray, "Enabling startup keeps the independently selected tray mode");
        fresh.AllowExit(); fresh.Close(); Dispatcher.UIThread.RunJobs();
        var visibleRestart = new MainWindow(library, false, launchArguments: new[] { "--after-update", "123" });
        visibleRestart.Show(); Dispatcher.UIThread.RunJobs();
        check(visibleRestart.IsVisible, "A visible portable update restart retains its window despite a stored tray preference");
        visibleRestart.AllowExit(); visibleRestart.Close(); Dispatcher.UIThread.RunJobs();
        var setupRestart = new MainWindow(library, false, launchArguments: new[] { "--show-after-setup" });
        setupRestart.Show(); Dispatcher.UIThread.RunJobs();
        check(setupRestart.IsVisible, "An installed update reopens the status window despite a stored tray preference");
        setupRestart.AllowExit(); setupRestart.Close(); Dispatcher.UIThread.RunJobs();
    }

    public static void RunWindow(Action<bool,string> check,string root,bool screenshots)
    {
        var library=new LocalLibraryService(Path.Combine(root,"features-window"));
        library.Save(new LibraryState { Games=new(){ new SavedGame { Id=801,Title="Feature fixture",IsWishlisted=true,Platforms="PC",ClaimUrl="https://store.epicgames.com/fixture" } } });
        var window=new MainWindow(library,false); window.Show();
        void Settle(){Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();}
        object? Invoke(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,args);
        void Click(string name){window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Settle();}
        string Title()=>window.FindControl<TextBlock>("PageTitle")!.Text ?? "";
        Settle();

        check(!(bool)typeof(MainWindow).GetProperty("NeedsSetup",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!,"An existing library from before 0.8.0 does not get the setup wizard");
        var fresh=new MainWindow(new LocalLibraryService(Path.Combine(root,"features-fresh")),false);
        check((bool)typeof(MainWindow).GetProperty("NeedsSetup",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(fresh)!,"A brand-new library gets the setup wizard");
        fresh.AllowExit(); fresh.Close();

        Click("NavWishlist"); Click("NavClaimed"); Click("NavAll");
        check(window.GoBack() && Title()=="Claimed Backlog" && window.GoBack() && Title()=="My Wishlist","Back returns through visited pages");
        window.KeyPress(Key.Left,RawInputModifiers.Alt,PhysicalKey.ArrowLeft,null); window.KeyRelease(Key.Left,RawInputModifiers.Alt,PhysicalKey.ArrowLeft,null); Settle();
        check(Title()=="Discover Free Games" && !window.GoBack(),"Alt+Left goes back, and Back stops at the first page");

        var toggle=window.FindControl<Button>("AutoRefreshToggleButton")!;
        check((toggle.Content as string ?? "").Contains("20 min"),"The status card shows the refresh interval");
        Click("AutoRefreshToggleButton");
        check(library.Load().AutoRefreshPaused && (toggle.Content as string ?? "").StartsWith("Paused · Resume") && window.TrayStatusLook==TrayLook.Paused && window.FindControl<CheckBox>("AutoRefreshPausedCheck")!.IsChecked==true,"Pausing auto-refresh is saved, shown in Settings and marks the tray");
        Click("AutoRefreshToggleButton");
        check(!library.Load().AutoRefreshPaused && window.TrayStatusLook==TrayLook.Ready,"Resuming auto-refresh clears the pause");
        window.FindControl<ComboBox>("AutoRefreshBox")!.SelectedIndex=3; Settle();
        check(library.Load().AutoRefreshMinutes==60 && (toggle.Content as string ?? "").Contains("hourly"),"The refresh interval is saved");
        window.FindControl<ComboBox>("AutoRefreshBox")!.SelectedIndex=1; Settle();

        var hotkeys=window.FindControl<ComboBox>("ShowHotkeyBox")!;
        check(hotkeys.ItemCount==GlobalHotkey.Choices.Count && (hotkeys.SelectedItem as HotkeyChoice)?.Text=="Ctrl+Alt+D","Settings lists the show/hide shortcut, Ctrl+Alt+D by default");
        hotkeys.SelectedItem=GlobalHotkey.Choices[0]; Settle();
        check(library.Load().ShowHotkey=="None","Turning the shortcut off is saved");

        Invoke("RecordRefreshResult",new[]{"a"},Array.Empty<string>(),null);
        window.Hide(); Settle();
        Invoke("RecordRefreshResult",new[]{"a","b","c"},Array.Empty<string>(),new Dictionary<string,string>{["b"]="Game B",["c"]="Game C"});
        check(window.LastNotification=="2 new free games\nGame B\nGame C","New offers found while hidden produce a notification naming them");
        window.FindControl<CheckBox>("NotifyNewOffersCheck")!.IsChecked=false; Settle();
        Invoke("RecordRefreshResult",new[]{"a","b","c","d"},Array.Empty<string>(),new Dictionary<string,string>{["d"]="Game D"});
        check(!library.Load().NotifyNewOffers && window.LastNotification!.Contains("Game C") && !window.LastNotification.Contains("Game D"),"With notifications off, new offers only mark the tray");
        window.FindControl<CheckBox>("NotifyNewOffersCheck")!.IsChecked=true;
        window.ToggleFromTray(); Settle();
        check(window.IsVisible,"Clicking the tray icon brings a hidden LootDrop back");

        Invoke("RecordActivity","Manual",3,1,new[]{new FeedResult{Name="GamerPower",Ok=true,Offers=3}});
        Click("NavSettings");
        window.FindControl<StackPanel>("SettingsSubmenu")!.Children.OfType<Button>().Single(b=>b.Tag as string=="activity").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
        var list=window.FindControl<ItemsControl>("ActivityList")!;
        check(window.FindControl<Border>("SettingsActivityPanel")!.IsVisible && list.ItemCount==1 && !window.FindControl<TextBlock>("ActivityEmptyText")!.IsVisible,"Activity & reports lists recorded refreshes");
        Click("ClearActivityButton");
        check(list.ItemCount==0 && window.FindControl<TextBlock>("ActivityEmptyText")!.IsVisible,"Clear activity empties the log");
        check(!window.FindControl<Button>("InstallUpdateButton")!.IsEnabled && (window.FindControl<TextBlock>("InstallUpdateNote")!.Text ?? "").Contains("Check for app updates"),"Install update stays off without an update and explains the next step");

        var wizard=new SetupWizardWindow(new SetupChoices("Purple","outfit",Array.Empty<string>(),Array.Empty<string>(),true,false,false,true,20),window.Resources,window.FontFamily,window.Icon);
        check(wizard.Page==0 && !wizard.BackButton.IsEnabled && wizard.NextButton.Content as string=="Next","Setup starts on step one");
        wizard.ThemeBox.SelectedItem="Gold"; wizard.PlatformChecks.Single(c=>c.Tag as string=="PC").IsChecked=true; wizard.StoreChecks.Single(c=>c.Tag as string=="GOG").IsChecked=true;
        wizard.CloseCheck.IsChecked=true; wizard.RefreshBox.SelectedIndex=2; wizard.GoTo(2);
        check(wizard.NextButton.Content as string=="Finish" && wizard.BackButton.IsEnabled,"The last setup step offers Finish");
        Invoke("ApplySetupChoices",wizard.Collect());
        var applied=library.Load();
        check(applied.SetupCompleted==true && applied.ThemeName=="Gold" && applied.SelectedPlatforms.SequenceEqual(new[]{"PC"}) && applied.SelectedStores.SequenceEqual(new[]{"GOG"}) && applied.RememberFiltersOnLaunch && applied.CloseToTray && applied.AutoRefreshMinutes==30 && !applied.StartWithWindows,"Finishing setup applies and saves every choice without touching Windows startup in tests");

        if(screenshots){ using var frame=window.CaptureRenderedFrame(); frame!.Save(Path.Combine(AppContext.BaseDirectory,"theme-screenshots","Activity-0.8.0.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        window.AllowExit(); window.Close(); Settle();
    }
}
