using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;
using System.Reflection;

// 0.7.16: navigation and quality-of-life options ported from RMPCS and RustyLlama.
internal static class NavigationQolChecks
{
    public static void RunCore(Action<bool,string> check, string root)
    {
        check(NavigationLayout.Width(double.NaN)==NavigationLayout.DefaultWidth && NavigationLayout.Width(double.PositiveInfinity)==NavigationLayout.DefaultWidth,"Unreadable navigation width falls back to the default");
        check(NavigationLayout.Width(10)==160 && NavigationLayout.Width(9999)==360 && NavigationLayout.Width(250.4)==250,"Navigation width is clamped to 160–360 px and rounded");

        var primary=new PixelRect(0,0,1920,1040); var left=new PixelRect(-2560,0,2560,1400);
        var minimum=new PixelSize(1000,700);
        check(WindowPlacement.Fit(new PixelRect(4000,100,1280,850),new[]{primary},minimum)==null,"Window remembered on a disconnected display is not restored off-screen");
        check(WindowPlacement.Fit(new PixelRect(1850,100,1280,850),new[]{primary},minimum)==null,"A window with only a sliver on-screen is reopened normally instead");
        check(WindowPlacement.Fit(new PixelRect(1000,300,1280,850),new[]{primary},minimum)==new PixelRect(640,190,1280,850),"A partly off-screen window is moved fully onto its display");
        check(WindowPlacement.Fit(new PixelRect(-2000,50,1300,900),new[]{primary,left},minimum)==new PixelRect(-2000,50,1300,900),"A window on a display left of the primary keeps its negative coordinates");
        check(WindowPlacement.Fit(new PixelRect(0,0,3000,2000),new[]{primary},minimum)==new PixelRect(0,0,1920,1040),"An oversized remembered window shrinks to the work area");
        check(WindowPlacement.Fit(new PixelRect(10,10,300,200),new[]{primary},minimum)==new PixelRect(10,10,1000,700),"A remembered size below the minimum is enlarged");
        check(WindowPlacement.Fit(new PixelRect(10,10,0,700),new[]{primary},minimum)==null && WindowPlacement.Fit(new PixelRect(10,10,1000,700),Array.Empty<PixelRect>(),minimum)==null,"Empty sizes and missing displays fail safely");
        var at132=new PixelRect(0,0,1920,1032);
        check(WindowPlacement.FitDefault(new PixelSize(1690,1122),at132,new PixelSize(1320,924),21)==new PixelRect(115,21,1690,990),"First launch shrinks a too-tall default window to fit above the taskbar and centers it");
        check(WindowPlacement.FitDefault(new PixelSize(1280,850),new PixelRect(-2560,0,2560,1400),new PixelSize(1000,700),16)==new PixelRect(-1920,275,1280,850),"First launch keeps the default size when it fits and centers it, even on negative coordinates");
        check(WindowPlacement.FitDefault(new PixelSize(1280,850),new PixelRect(0,0,1024,600),new PixelSize(1000,700),16)==new PixelRect(12,0,1000,600),"First launch never exceeds a work area smaller than the minimum size");
        check(WindowPlacement.IsReachable(new PixelRect(100,100,1280,850),new[]{primary}) && !WindowPlacement.IsReachable(new PixelRect(5000,100,1280,850),new[]{primary}),"Reachability detects a window stranded by a display change");

        var none=Array.Empty<string>();
        check(TrayStatus.For(false,0,none)==TrayLook.Ready && TrayStatus.BadgeHex(TrayLook.Ready)==null,"Tray shows the plain icon when nothing needs attention");
        check(TrayStatus.For(true,3,new[]{"Epic Games"})==TrayLook.Refreshing,"A refresh in progress takes priority in the tray");
        check(TrayStatus.For(false,3,new[]{"Epic Games"})==TrayLook.FeedProblem,"A feed problem is never hidden behind new-offer news");
        check(TrayStatus.For(false,2,none)==TrayLook.NewOffers && TrayStatus.Tip(false,2,none)=="LootDrop • 2 new offers","New offers are counted in the tray tooltip");
        var tip=TrayStatus.Tip(true,999,Enumerable.Range(0,40).Select(i=>"Very long provider name "+i).ToArray());
        check(tip.Length<=127 && tip.StartsWith("LootDrop • Refreshing offers",StringComparison.Ordinal),"Tray tooltip stays within the Windows 127-character limit");
        check(new[]{TrayLook.Refreshing,TrayLook.FeedProblem,TrayLook.NewOffers}.Select(TrayStatus.BadgeHex).Distinct().Count()==3,"Each tray state has its own badge color");

        var library=new LocalLibraryService(Path.Combine(root,"qol-settings"));
        var defaults=library.Load();
        check(defaults.NavigationWidth==220 && defaults.RememberWindow && defaults.ShowTaskbarButton && !defaults.ConfirmExit && defaults.WindowPixelWidth==0,"New window options default to the previous behavior");
        var folder=Path.Combine(root,"qol-legacy"); Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"library.json"),"{\"Games\":[],\"SidebarCollapsed\":false}");
        var legacy=new LocalLibraryService(folder).Load();
        check(legacy.ShowTaskbarButton && legacy.RememberWindow && legacy.NavigationWidth==220,"Libraries saved by 0.7.15 load with the new defaults");
        library.Save(new LibraryState { NavigationWidth=300, ConfirmExit=true, ShowTaskbarButton=false, WindowX=-1500, WindowY=40, WindowPixelWidth=1400, WindowPixelHeight=900, WindowMaximized=true });
        var transfer=new LibraryTransferService(library);
        var exported=System.Text.Json.JsonSerializer.Deserialize<LibraryExport>(transfer.Export())!.Library;
        check(exported.WindowPixelWidth==0 && exported.NavigationWidth==220 && !exported.ConfirmExit && exported.ShowTaskbarButton,"Collection export leaves out window placement and window options");
        var imported=transfer.Apply(transfer.PreviewExport(transfer.Export()));
        check(imported.WindowX==-1500 && imported.WindowPixelWidth==1400 && imported.NavigationWidth==300 && imported.ConfirmExit && !imported.ShowTaskbarButton,"Collection import keeps this PC's window options");
    }

    public static void RunWindow(Action<bool,string> check,string root,bool screenshots)
    {
        var library=new LocalLibraryService(Path.Combine(root,"qol-window"));
        library.Save(new LibraryState { NavigationWidth=300, Games=new(){ new SavedGame { Id=701,Title="Navigation fixture",IsWishlisted=true,Platforms="PC",ClaimUrl="https://store.epicgames.com/fixture" } } });
        var window=new MainWindow(library,false); window.Show();
        void Settle(){Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();}
        void Invoke(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,args);
        void Click(string name){window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Settle();}
        Settle();
        var shell=window.FindControl<Grid>("ShellGrid")!; var splitter=window.FindControl<GridSplitter>("NavigationSplitter")!;
        check(shell.ColumnDefinitions.Count==3 && shell.ColumnDefinitions[0].Width.Value==300 && splitter.IsVisible && Grid.GetColumn(splitter)==1,"Remembered navigation width is restored beside a visible divider");
        check(shell.ColumnDefinitions[0].MinWidth==160 && shell.ColumnDefinitions[0].MaxWidth==360,"Dragging the divider is bounded to 160–360 px");
        check(splitter.Focusable && splitter.KeyboardIncrement>0,"The divider can be resized from the keyboard");

        shell.ColumnDefinitions[0].Width=new GridLength(999); Settle(); window.UpdateLayout();
        Invoke("CaptureNavigationWidth"); Settle();
        check(library.Load().NavigationWidth==360 && shell.ColumnDefinitions[0].Width.Value==360,"A drag beyond the limit is saved at the maximum width");
        check(window.FindControl<TextBlock>("NavigationWidthText")!.Text!.Contains("360 px"),"Settings shows the current navigation width");
        Click("ResetNavigationWidthButton");
        check(library.Load().NavigationWidth==220 && shell.ColumnDefinitions[0].Width.Value==220,"Reset navigation width restores and saves the default");

        var collapse=window.FindControl<CheckBox>("SidebarCollapsedCheck")!;
        collapse.IsChecked=true; Settle();
        check(!splitter.IsVisible && shell.ColumnDefinitions[0].Width.Value==NavigationLayout.CompactWidth && shell.ColumnDefinitions[1].Width.Value==0,"Compact navigation hides the divider and keeps its fixed icon width");
        check(window.FindControl<Button>("NavQuitButton")!.IsVisible && window.FindControl<TextBlock>("FooterVersionText")!.IsVisible,"Quit and the version stay available in compact navigation");
        collapse.IsChecked=false;
        window.FindControl<ComboBox>("SidebarPositionBox")!.SelectedIndex=1; Settle();
        check(Grid.GetColumn(window.FindControl<Border>("SidebarPanel")!)==2 && Grid.GetColumn(window.FindControl<Grid>("MainArea")!)==0 && shell.ColumnDefinitions[2].Width.Value==220,"Right-side navigation mirrors the divider and keeps its width");
        window.FindControl<ComboBox>("SidebarPositionBox")!.SelectedIndex=0; Settle();

        Invoke("SetDockAppearance",true); Settle();
        check(!splitter.IsVisible && shell.ColumnDefinitions.Count==1,"Desktop sidebar mode hides the navigation divider");
        Invoke("SetDockAppearance",false); Settle();
        check(splitter.IsVisible && shell.ColumnDefinitions.Count==3 && shell.ColumnDefinitions[0].Width.Value==220,"Leaving desktop sidebar mode restores the resizable navigation");

        var version=UpdateService.CurrentVersionText;
        check(window.FindControl<TextBlock>("FooterVersionText")!.Text=="v"+version && window.FindControl<TextBlock>("HelpVersionText")!.Text!.EndsWith(version,StringComparison.Ordinal),"Footer and Help show the running version instead of a hard-coded one");
        check(window.FindControl<Button>("NavDockButton")!.IsEnabled==window.FindControl<CheckBox>("DockEnableCheck")!.IsEnabled,"The footer Desktop sidebar button is only enabled where docking is supported");
        Click("NavDockButton");
        check(!library.Load().DesktopDockEnabled,"The footer Desktop sidebar button never enables docking where it is unsupported");

        var descriptions=new Dictionary<string,string>();
        foreach(var nav in new[]{"NavDiscover","NavWishlist","NavClaimed","NavAll","NavValuable","NavRecent"})
        { Click(nav); descriptions[nav]=window.FindControl<TextBlock>("PageDescription")!.Text ?? ""; }
        check(descriptions.Values.All(d=>d.Length>20) && descriptions.Values.Distinct().Count()==6,"Each collection page shows its own description under the title");
        Click("NavDiscover");

        var taskbar=window.FindControl<CheckBox>("ShowTaskbarButtonCheck")!; var minimize=window.FindControl<CheckBox>("MinimizeToTrayCheck")!;
        taskbar.IsChecked=false; Settle();
        check(!library.Load().ShowTaskbarButton && !minimize.IsEnabled && !window.ShowInTaskbar,"Hiding the taskbar button is saved and minimizing then always uses the tray");
        taskbar.IsChecked=true; Settle();
        check(library.Load().ShowTaskbarButton && minimize.IsEnabled && window.ShowInTaskbar,"Showing the taskbar button again restores the minimize choice");
        window.FindControl<CheckBox>("ConfirmExitCheck")!.IsChecked=true; Settle();
        check(library.Load().ConfirmExit,"Ask before quitting is saved");
        var exitDialog=(Window)typeof(MainWindow).GetMethod("CreateExitDialog",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,null)!;
        check(!exitDialog.CanMinimize && !exitDialog.CanMaximize && !exitDialog.CanResize && !exitDialog.ShowInTaskbar && ReferenceEquals(exitDialog.Icon,window.Icon),"Quit confirmation is a plain dialog with the themed icon and no minimize, maximize or taskbar entry");
        window.FindControl<CheckBox>("ConfirmExitCheck")!.IsChecked=false; Settle();
        window.FindControl<CheckBox>("RememberWindowCheck")!.IsChecked=false; Settle();
        var forgotten=library.Load();
        check(!forgotten.RememberWindow && forgotten.WindowPixelWidth==0 && !forgotten.WindowMaximized,"Turning off Remember window clears the stored position");
        window.FindControl<CheckBox>("RememberWindowCheck")!.IsChecked=true; Settle();

        Invoke("RecordRefreshResult",new[]{"a","b"},Array.Empty<string>(),null);
        check(window.TrayStatusLook==TrayLook.Ready,"The first refresh only sets the new-offer baseline");
        window.Hide(); Settle();
        Invoke("RecordRefreshResult",new[]{"a","b","c","d"},Array.Empty<string>(),new Dictionary<string,string>{["c"]="Game C",["d"]="Game D"});
        check(window.TrayStatusLook==TrayLook.NewOffers && window.TrayStatusTip=="LootDrop • 2 new offers","Offers that arrive while LootDrop is hidden mark the tray icon");
        Invoke("RecordRefreshResult",new[]{"a","b","c","d"},new[]{"CheapShark"},null);
        check(window.TrayStatusLook==TrayLook.FeedProblem && window.TrayStatusTip.Contains("2 new offers") && window.TrayStatusTip.Contains("CheapShark"),"A failed feed is shown in the tray without losing the new-offer count");
        var trays=TrayIcon.GetIcons(Application.Current!);
        check(trays!=null && trays.Count>0 && trays.All(t=>t.Icon!=null && !ReferenceEquals(t.Icon,window.Icon) && t.ToolTipText==window.TrayStatusTip),"The tray icon gets a status badge and the status tooltip");
        Invoke("SetTrayRefreshing",true);
        check(window.TrayStatusLook==TrayLook.Refreshing,"The tray shows when a refresh is running");
        Invoke("SetTrayRefreshing",false);
        window.RestoreFromTray(); Settle();
        check(window.IsVisible && window.ShowInTaskbar,"Restoring from the tray honors the taskbar-button option");

        if(screenshots){ using var frame=window.CaptureRenderedFrame(); frame!.Save(Path.Combine(AppContext.BaseDirectory,"theme-screenshots","Navigation-footer-0.7.16.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        window.AllowExit(); window.Close(); Settle();
        check(TrayIcon.GetIcons(Application.Current!)!.All(t=>t.ToolTipText=="LootDrop • Ready"),"Closing the window clears the tray status");
    }
}
