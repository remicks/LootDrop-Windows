using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using LootDrop.Services;
using Microsoft.Win32;

namespace LootDrop.Setup;

/// <summary>
/// Themed per-user installer, the Avalonia twin of RustyLlama's: welcome, install options, progress and finish.
/// With --silent (or the Inno switches older LootDrop versions pass) it installs over the existing copy without questions.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SetupWindow : Window
{
    private enum Page { Welcome, Options, Installing, Done }
    private const string TestRoot = @"Software\LootDrop-Tests\setup-ui";
    private static readonly Version SetupVersion = Normalize(typeof(SetupWindow).Assembly.GetName().Version ?? new Version(0, 0, 0));
    private static string VersionText => SetupVersion.ToString(3);

    private readonly SetupOptions options;
    /// <summary>--ui-test's scratch folder. Always null in the shipped setup, which is built without SETUP_TESTS.</summary>
    private readonly string? uiTestFolder = null;
    private readonly Installation install;
    private readonly string? existing;
    private Page page = Page.Welcome;
    private readonly Panel host = new();
    private readonly Dictionary<Page, Control> pages = new();
    private readonly TextBlock heading = new() { FontSize = 26, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock intro = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) };
    // Enter presses the main button and Esc cancels, like the dialogs.
    private readonly Button back = new() { Content = "Back", Width = 110, Margin = new Thickness(0) }, next = new() { Content = "Next", Width = 110, Margin = new Thickness(0), IsDefault = true }, cancel = new() { Content = "Cancel", Width = 68, IsCancel = true };
    // Options
    private readonly TextBox folder = new();
    private readonly CheckBox startMenu = new() { Content = "Start menu shortcut", IsChecked = true }, desktop = new() { Content = "Desktop shortcut", IsChecked = true },
        startup = new() { Content = "Start LootDrop in the tray when I sign in to Windows" }, launch = new() { Content = "Open LootDrop when setup finishes", IsChecked = true };
    // Installing
    private readonly ProgressBar bar = new() { Height = 8, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 210, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 };
    private readonly TextBlock doneText = new() { TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? work;
    private string installedFolder = "";
    private bool installed;
#if SETUP_TESTS
    private bool silentTest;
    private bool captureOnly;
    /// <summary>No questions: --silent, or the UI test's quiet-update pass.</summary>
    private bool Silent => options.Silent || silentTest;
#else
    /// <summary>No questions: --silent.</summary>
    private bool Silent => options.Silent;
#endif

    /// <summary>0 when LootDrop was installed, 1602 when setup was cancelled before anything changed, 1603 when it failed.</summary>
    public int ExitCode { get; private set; } = Installation.ExitCancelled;

    internal SetupWindow(SetupOptions options)
    {
        this.options = options;
#if SETUP_TESTS
        uiTestFolder = options.UiTestFolder is { } test ? Path.GetFullPath(test) : null;
#endif
        var testing = uiTestFolder != null;
        // UI tests install into a throwaway folder with redirected registry keys and shortcut folders.
        install = testing ? new Installation
        {
            UninstallKey = TestRoot + @"\Uninstall\" + Installation.KeyName, InnoUninstallKey = TestRoot + @"\Uninstall\" + Installation.InnoAppId + "_is1",
            RunKey = TestRoot + @"\Run", StartMenuFolder = Path.Combine(uiTestFolder!, "start"), DesktopFolder = Path.Combine(uiTestFolder!, "desktop")
        } : new Installation();
#if SETUP_TESTS
        captureOnly = testing && Environment.GetEnvironmentVariable("LOOTDROP_SETUP_CAPTURE_ONLY") == "1";
        if (captureOnly)
        {
            ShowActivated = false;
            ShowInTaskbar = false;
            Opacity = 0;
            Directory.CreateDirectory(uiTestFolder!);
        }
        else if (testing) PrepareUiTest();
#endif
#if SETUP_TESTS
        existing = captureOnly ? null : install.ExistingFolder();
#else
        existing = install.ExistingFolder();
#endif
        // 780×600 when it fits; on small or zoomed screens the window shrinks to the work area (Opened) and the pages scroll.
        Title = "LootDrop " + VersionText + " setup"; Width = 760; Height = 600; MinWidth = 640; MinHeight = 480; CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ScrollViewer.SetVerticalScrollBarVisibility(log, ScrollBarVisibility.Auto);
        try { using var icon = AssetLoader.Open(new Uri(SetupApp.ResourceRoot + "Assets/lootdrop-purple.ico")); Icon = new WindowIcon(icon); } catch (Exception) { }
        Background = Brush("AppBackgroundBrush"); Foreground = Brush("PrimaryTextBrush"); FontFamily = SetupApp.InterfaceFont; FontSize = 14;
        intro.Foreground = Brush("MutedTextBrush"); bar.Foreground = Brush("AccentBrush"); bar.Background = Brush("InputBrush");
        Styles.Add(new Style(x => x.OfType<Button>().Class("quiet")) { Setters = { new Setter(BackgroundProperty, Brushes.Transparent), new Setter(ForegroundProperty, Brush("MutedTextBrush")) } });

        folder.Text = Installation.ResolveSetupFolder(options.Folder, existing, testing ? uiTestFolder! : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (existing != null) { startMenu.IsChecked = install.HasStartMenuShortcut(existing); desktop.IsChecked = install.HasDesktopShortcut(existing); }
#if SETUP_TESTS
        startup.IsChecked = !captureOnly && install.StartsWithWindows();
#else
        startup.IsChecked = install.StartsWithWindows();
#endif
        pages[Page.Welcome] = Welcome(); pages[Page.Options] = Options(); pages[Page.Installing] = Installing(); pages[Page.Done] = Done();
        foreach (var p in pages.Values) host.Children.Add(p);

        next.Classes.Add("selected"); cancel.Classes.Add("quiet");
        back.BorderBrush = Brush("BorderBrush"); back.BorderThickness = new Thickness(1);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { back, next } };
        var buttons = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        buttons.Children.Add(cancel); buttons.Children.Add(actions);
        back.Click += (_, _) => Go(page - 1);
        next.Click += async (_, _) => await NextAsync();
        cancel.Click += (_, _) => { work?.Cancel(); if (page != Page.Installing) Close(); };
        var content = new DockPanel { Margin = new Thickness(30, 26, 30, 22) };
        var top = new StackPanel { Children = { heading, intro } };
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        var pagesScroll = new ScrollViewer { Content = host, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        content.Children.Add(top); content.Children.Add(buttons); content.Children.Add(pagesScroll);
        var brand = Brand();
        var root = new DockPanel { Background = Background };
        DockPanel.SetDock(brand, Dock.Left); root.Children.Add(brand); root.Children.Add(content);
        Content = root;
        Closing += (_, e) => { if (page == Page.Installing && work != null) { e.Cancel = true; work.Cancel(); } };
        Opened += (_, _) => FitToWorkArea();
        Go(Page.Welcome);
#if SETUP_TESTS
        if (captureOnly) Opened += async (_, _) => await CapturePagesAsync();
        else if (testing) Opened += async (_, _) => await RunUiTestAsync();
        else
#endif
        if (options.Silent) Opened += async (_, _) => await RunSilentAsync();
    }

    /// <summary>Keeps the whole window, buttons included, above the taskbar on small or zoomed screens (1366×768 at 125%, say).</summary>
    private void FitToWorkArea()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        var area = screen.WorkingArea;
        double maxWidth = area.Width / scale, maxHeight = area.Height / scale;
        if (Width <= maxWidth && Height <= maxHeight) return;
        MinWidth = Math.Min(MinWidth, maxWidth); MinHeight = Math.Min(MinHeight, maxHeight);
        Width = Math.Min(Width, maxWidth); Height = Math.Min(Height, maxHeight);
        Position = new PixelPoint(area.X + (int)Math.Max(0, (area.Width - Width * scale) / 2), area.Y + (int)Math.Max(0, (area.Height - Height * scale) / 2));
    }

    private static IBrush Brush(string key) => Application.Current!.Resources.TryGetResource(key, null, out var value) && value is IBrush brush ? brush : Brushes.Gray;
    private static Version Normalize(Version v) => ReleaseVersion.Normalize(v);
    private static TextBlock Muted(string text, double top = 6) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, top, 0, 0), Foreground = Brush("MutedTextBrush") };

    /// <summary>Left brand panel, like LootDrop's navigation: name, tagline, logo, version and who made it.</summary>
    private Control Brand()
    {
        var panel = new DockPanel();
        var maker = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var emblem = new Border { Width = 30, Height = 30, Background = Brushes.Black, CornerRadius = new CornerRadius(6), ClipToBounds = true };
        try { using var duo = AssetLoader.Open(new Uri(SetupApp.ResourceRoot + "Assets/Branding/degenerates-inc-duo.png")); emblem.Child = new Image { Source = new Bitmap(duo), Stretch = Stretch.Uniform }; } catch (Exception) { }
        maker.Children.Add(emblem);
        maker.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Children =
        {
            new TextBlock { Text = "MADE BY", FontSize = 8, Foreground = Brush("MutedTextBrush") },
            new TextBlock { Text = "Degenerates Inc.", FontSize = 11 }
        } });
        DockPanel.SetDock(maker, Dock.Bottom); panel.Children.Add(maker);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "LOOTDROP", FontSize = 26, FontWeight = FontWeight.SemiBold, Foreground = Brush("TextAccentBrush") });
        stack.Children.Add(new TextBlock { Text = "YOUR FREE GAME RADAR", FontSize = 10, Foreground = Brush("MutedTextBrush"), Margin = new Thickness(2, 2, 0, 24) });
        try
        {
            using var logo = AssetLoader.Open(new Uri(SetupApp.ResourceRoot + "Assets/lootdrop-purple.png"));
            stack.Children.Add(new Border { Width = 150, Height = 150, CornerRadius = new CornerRadius(30), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new Image { Source = new Bitmap(logo), Stretch = Stretch.UniformToFill } });
        }
        catch (Exception) { }
        stack.Children.Add(new TextBlock { Text = "Version " + VersionText + "\nInstalls for this Windows user.\nNo administrator rights needed.", FontSize = 11, LineHeight = 17, Margin = new Thickness(2, 22, 0, 0), Foreground = Brush("MutedTextBrush") });
        panel.Children.Add(stack);
        return new Border { Width = 210, Padding = new Thickness(22, 28, 18, 22), BorderThickness = new Thickness(0, 0, 1, 0), Background = Brush("SidebarBrush"), BorderBrush = Brush("BorderBrush"), Child = panel };
    }

    private Control Welcome()
    {
        var panel = new StackPanel();
        foreach (var line in new[] { "Finds free game giveaways from Epic Games, Steam, GOG and more.", "Keeps your wishlist and claimed games on this PC.",
            "Shows which claimed games are installed and starts them with Play.", "Waits in the tray and tells you when new free games arrive." })
            panel.Children.Add(new TextBlock { Text = "•  " + line, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        if (existing != null)
            panel.Children.Add(Muted("LootDrop is already installed in " + existing + ". Setup will update it and keep your collection and settings." +
                (install.IsInnoInstall(existing) ? " It also replaces the old installer, so LootDrop keeps a single entry in Installed apps." : ""), 14));
        return panel;
    }

    private Control Options()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Install folder", Margin = new Thickness(0, 0, 0, 6) });
        var browse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += async (_, _) =>
        {
            var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where to install LootDrop", AllowMultiple = false });
            if (chosen.Count == 0 || chosen[0].TryGetLocalPath() is not { } path) return;
            folder.Text = File.Exists(Path.Combine(path, Installation.ExeName)) || Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).Equals("LootDrop", StringComparison.OrdinalIgnoreCase)
                ? path : Path.Combine(path, "LootDrop");
        };
        var row = new DockPanel(); DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(folder); panel.Children.Add(row);
        panel.Children.Add(Muted("Your collection and settings are kept separately in %LOCALAPPDATA%\\LootDrop, so updating or uninstalling never touches them."));
        if (Application.Current!.TryFindResource("PreferenceSwitch", out var theme) && theme is ControlTheme switchTheme)
            foreach (var box in new[] { startMenu, desktop, startup, launch }) box.Theme = switchTheme;
        foreach (var box in new[] { startMenu, desktop, startup, launch })
        { box.Margin = new Thickness(0, box == startMenu ? 20 : 0, 0, 10); panel.Children.Add(box); }
        return panel;
    }

    private Control Installing() => new StackPanel { Children = { status, bar, log } };
    private Control Done() => new StackPanel { Children = { doneText } };

    private void Go(Page target)
    {
        page = target;
        foreach (var (key, element) in pages) element.IsVisible = key == target;
        (heading.Text, intro.Text) = target switch
        {
            Page.Welcome => ((existing != null ? "Update LootDrop to " : "Install LootDrop ") + VersionText, "Your free game radar: discover giveaways and build your collection."),
            Page.Options => ("Where and how", "Choose the install folder and shortcuts."),
            Page.Installing => (existing != null ? "Updating" : "Installing", "This only takes a moment."),
            _ => ExitCode == Installation.ExitFailed ? ("Setup didn't finish", "") : ("All set", installed ? "LootDrop is ready." : ""),
        };
        back.IsVisible = target == Page.Options;
        next.Content = target switch { Page.Welcome => "Get started", Page.Options => existing != null ? "Update" : "Install", Page.Done => "Finish", _ => "Next" };
        next.IsEnabled = target != Page.Installing; cancel.IsVisible = target != Page.Done;
    }

    private async Task NextAsync()
    {
        switch (page)
        {
            case Page.Welcome: Go(Page.Options); break;
            case Page.Options:
                var path = (folder.Text ?? "").Trim();
                if (!Installation.IsSafeTarget(path)) { await TellAsync("Install folder", "Choose a dedicated folder for LootDrop (for example " + Installation.DefaultFolder + ")."); return; }
                if (!Installation.IsEmptyOrExistingInstall(Path.GetFullPath(path))) { await TellAsync("Install folder", "That folder already has other files in it. Choose an empty folder or an existing LootDrop folder (for example " + Installation.DefaultFolder + ")."); return; }
                Go(Page.Installing); await InstallAsync(); break;
            case Page.Done:
                if (installed && launch.IsChecked == true && uiTestFolder == null) Launch(installedFolder);
                Close(); break;
        }
    }

    private static bool Launch(string folder, bool showAfterSetup = false)
    {
        var exe = Path.Combine(folder, Installation.ExeName);
        if (!File.Exists(exe)) return false;
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
            if (showAfterSetup) start.ArgumentList.Add("--show-after-setup");
            Process.Start(start)?.Dispose(); return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>
    /// After a failed or cancelled --relaunch update: the in-app updater closed LootDrop to run setup, so reopen the copy that is still
    /// in the folder (LootDrop then says the update didn't finish) and say so here. A failed install puts the old program files back.
    /// </summary>
    private void ReopenPrevious()
    {
        string target;
        try { target = Path.TrimEndingDirectorySeparator(Path.GetFullPath((folder.Text ?? "").Trim())); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (Launch(target, showAfterSetup: true)) doneText.Text += "\n\nThe LootDrop that was already installed has been reopened.";
    }

    /// <summary>Last resort for an error nothing else caught: end on the Done page with the reason instead of crashing.</summary>
    internal void ShowUnexpectedError(Exception ex)
    {
        if (ExitCode != Installation.ExitSuccess) ExitCode = Installation.ExitFailed;
        try
        {
            Log("Setup ran into a problem: " + ex.Message);
            doneText.Text = "Setup ran into a problem and stopped:\n" + ex.Message + (installed ? "" : "\n\nLootDrop was not installed.");
            launch.IsChecked = false;
            if (options.Silent && options.Relaunch && !installed && page != Page.Done) ReopenPrevious();
            Go(Page.Done);
        }
        catch (Exception) { Close(); }
    }

    private void Log(string line) { log.Text = (log.Text ?? "") + line + Environment.NewLine; log.CaretIndex = log.Text.Length; status.Text = line; }
    /// <summary>The portable ZIP embedded at release time. Only the test build can take another one with --payload.</summary>
    private Stream? Payload() =>
#if SETUP_TESTS
        options.Payload != null ? File.OpenRead(options.Payload) :
#endif
        typeof(SetupWindow).Assembly.GetManifestResourceStream("LootDrop-app.zip");

    private static List<Process> RunningCopies(string target)
    {
        var prefix = Path.TrimEndingDirectorySeparator(target) + Path.DirectorySeparatorChar;
        var found = new List<Process>();
        foreach (var process in Process.GetProcessesByName("LootDrop"))
        {
            try { if (process.MainModule?.FileName is { } file && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { found.Add(process); continue; } }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            process.Dispose();
        }
        return found;
    }

    /// <summary>Waits for LootDrop running from the install folder to exit: asks interactively, waits quietly (up to a minute) when silent.</summary>
    private async Task WaitForLootDropToCloseAsync(string target, CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var running = RunningCopies(target);
            var any = running.Count > 0;
            foreach (var p in running) p.Dispose();
            if (!any) return;
            if (Silent)
            {
                if (DateTime.UtcNow > deadline) throw new InvalidOperationException("LootDrop is still running from " + target + ". Exit it from its tray menu and run setup again.");
                Log("Waiting for LootDrop to close…");
                await Task.Delay(1000, token);
                continue;
            }
            if (!await AskAsync("Close LootDrop", "LootDrop is running from " + target + ".\n\nChoose Exit LootDrop from its tray menu, then press Try again.", "Try again", "Cancel setup"))
                throw new OperationCanceledException();
        }
    }

    private async Task InstallAsync()
    {
        work = new CancellationTokenSource();
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath((folder.Text ?? "").Trim()));
        var temp = Path.Combine(Path.GetTempPath(), "LootDrop-setup-" + Guid.NewGuid().ToString("N"));
        var updating = File.Exists(Path.Combine(target, Installation.ExeName));
        try
        {
            await WaitForLootDropToCloseAsync(target, work.Token);
            Directory.CreateDirectory(temp);
            Log("Unpacking LootDrop " + VersionText + "…"); bar.Value = 5;
            var zip = Path.Combine(temp, "app.zip");
            await using (var payload = Payload() ?? throw new InvalidOperationException("This setup file does not contain LootDrop. Download the Setup file again from the releases page."))
            await using (var output = File.Create(zip)) await payload.CopyToAsync(output, work.Token);
            bar.Value = 25;
            Log(updating ? "Updating the program files in " + target + "…" : "Copying program files to " + target + "…");
            var token = work.Token;
            await Task.Run(() => Installation.InstallFiles(zip, target, temp, SetupVersion), token);
            installedFolder = target; installed = true; bar.Value = 70;
            if (install.IsInnoInstall(target) || Directory.EnumerateFiles(target, "unins*").Any())
            {
                Log("Replacing the old installer's uninstaller and Installed apps entry…");
                install.RemoveInnoLeftovers(target);
            }
            Log("Adding shortcuts and the Installed apps entry…");
            long bytes = Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            install.Register(target, bytes, SetupVersion);
            var registeredTrayMode = install.StartupTrayMode();
            if (!Silent || !updating)
            {
                install.CreateShortcuts(target, startMenu.IsChecked == true, desktop.IsChecked == true);
                // The box says "in the tray", as 0.8.5 and earlier always registered: a new entry starts in the tray, an existing one keeps its mode.
                install.SetStartWithWindows(target, startup.IsChecked == true, registeredTrayMode ?? true);
            }
            else
            {
                install.MigrateStartMenuShortcut(target);
                if (registeredTrayMode is { } inTray) install.SetStartWithWindows(target, true, inTray);
            }
            bar.Value = 100;
            Log("LootDrop " + VersionText + " is installed.");
#if SETUP_TESTS
            if (uiTestFolder != null) { await Task.Delay(100); Snap("3-installing"); }
#endif
            ExitCode = Installation.ExitSuccess;
            doneText.Text = "LootDrop " + VersionText + " is installed in " + target + "." +
                "\n\nYour collection and settings are in %LOCALAPPDATA%\\LootDrop" + (updating ? " and were kept." : ". The first time LootDrop opens, a short setup helps you pick a look and the stores you play on.") +
                "\n\nUninstall any time from Windows Settings > Apps > Installed apps.";
        }
        catch (OperationCanceledException)
        {
            ExitCode = installed ? Installation.ExitSuccess : Installation.ExitCancelled;
            Log("Setup was cancelled.");
            doneText.Text = installed ? "Setup stopped after installing the program files. Run setup again to finish." : "Setup was cancelled. Nothing was installed or changed.";
            launch.IsChecked = false;
        }
        catch (Exception ex)
        {
            // Every other error too (a shortcut, registry or COM error after the files are copied, say): end on the Done page with the reason.
            ExitCode = Installation.ExitFailed;
            Log("Setup failed: " + ex.Message);
            doneText.Text = "LootDrop could not be " + (updating ? "updated" : "installed") + ":\n" + ex.Message +
                (installed ? "\n\nThe program files were copied, but setup couldn't finish. Run setup again to finish." : "\n\nNo program files were changed.");
            launch.IsChecked = false;
        }
        finally
        {
            work.Dispose(); work = null;
            try { Directory.Delete(temp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Go(Page.Done);
    }

    /// <summary>--silent: the in-app updater's one-step install over the existing copy, then (with --relaunch) LootDrop reopens.</summary>
    /// <remarks>When the update fails with --relaunch, LootDrop is reopened anyway and setup stays open on the Done page with the reason.</remarks>
    private async Task RunSilentAsync()
    {
#if SETUP_TESTS
        startup.IsChecked = !captureOnly && install.StartsWithWindows();
#else
        startup.IsChecked = install.StartsWithWindows();
#endif
        var text = (folder.Text ?? "").Trim();
        if (!Installation.IsSafeTarget(text) || !Installation.IsEmptyOrExistingInstall(Path.GetFullPath(text)))
        {
            ExitCode = Installation.ExitFailed;
            if (!options.Relaunch) { Close(); return; }
            Log("Setup can't install into " + text + ".");
            doneText.Text = "LootDrop could not be updated: setup can't install into " + text + ". No program files were changed.";
            launch.IsChecked = false;
            ReopenPrevious(); Go(Page.Done); return;
        }
        Go(Page.Installing);
        await InstallAsync();
        if (installed && options.Relaunch) Launch(installedFolder, showAfterSetup: true);
        if (ExitCode == Installation.ExitSuccess || !options.Relaunch) { Close(); return; }
        if (!installed) ReopenPrevious();
    }

    private Task TellAsync(string title, string message) => AskAsync(title, message, "OK", null);

    /// <summary>A small dialog in setup's own look.</summary>
    private async Task<bool> AskAsync(string title, string message, string ok, string? cancelText)
    {
        var dialog = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, CanMinimize = false, CanMaximize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Icon, Background = Background, Foreground = Foreground, FontFamily = FontFamily, FontSize = 14
        };
        var yes = new Button { Content = ok, MinWidth = 100, IsDefault = true }; yes.Classes.Add("selected");
        yes.Click += (_, _) => dialog.Close(true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        if (cancelText != null) { var no = new Button { Content = cancelText, MinWidth = 100, IsCancel = true }; no.Classes.Add("quiet"); no.Click += (_, _) => dialog.Close(false); buttons.Children.Add(no); }
        buttons.Children.Add(yes);
        dialog.Content = new StackPanel { Margin = new Thickness(24, 20), Spacing = 16, Children =
        {
            new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            buttons
        } };
        return await dialog.ShowDialog<bool>(this);
    }

#if SETUP_TESTS
    // ---------- --ui-test <folder> (test build only, -p:SetupTests=true) ----------

    private const string UiTestMarker = ".lootdrop-setup-ui-test";

    /// <summary>
    /// The UI test empties its folder before it starts, so it only runs in a folder that doesn't exist yet, is empty,
    /// or was made by an earlier UI test run (it holds the marker file the test writes).
    /// </summary>
    internal static bool IsUiTestFolder(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            return !Directory.Exists(full) || !Directory.EnumerateFileSystemEntries(full).Any() || File.Exists(Path.Combine(full, UiTestMarker));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A fake Inno Setup install of 0.8.3 in the test folder, registered under the redirected test keys, so the test covers taking it over.</summary>
    private void PrepareUiTest()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\LootDrop-Tests", false);
        if (!IsUiTestFolder(uiTestFolder!)) throw new InvalidOperationException("The UI test folder holds files the test didn't make: " + uiTestFolder);
        if (Directory.Exists(uiTestFolder)) Directory.Delete(uiTestFolder!, true);
        Directory.CreateDirectory(uiTestFolder!);
        File.WriteAllText(Path.Combine(uiTestFolder!, UiTestMarker), "Made by LootDrop Setup's UI test. The next test run empties this folder.");
        CreateFakeInnoInstall();
    }

    private string CreateFakeInnoInstall()
    {
        var old = Path.Combine(uiTestFolder!, "Programs", "LootDrop");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, Installation.ExeName), "old LootDrop 0.8.3 placeholder");
        File.WriteAllText(Path.Combine(old, "unins000.exe"), "old Inno uninstaller placeholder");
        File.WriteAllText(Path.Combine(old, "unins000.dat"), "old Inno uninstall log placeholder");
        using var inno = Registry.CurrentUser.CreateSubKey(install.InnoUninstallKey);
        inno.SetValue("InstallLocation", old + "\\"); inno.SetValue("DisplayVersion", "0.8.3"); inno.SetValue("DisplayName", "LootDrop Version 2 0.8.3");
        inno.SetValue("UninstallString", "\"" + Path.Combine(old, "unins000.exe") + "\"");
        // Inno always made a Start menu shortcut; the desktop one was opt-in.
        Shortcut.Create(install.LegacyStartMenuShortcut, Path.Combine(old, Installation.ExeName), old, "LootDrop");
        return old;
    }

    private async Task CapturePagesAsync()
    {
        try
        {
            // Visual fixture only: no invocation of InstallAsync, no real installer state.
            folder.Text = @"C:\Users\Example\AppData\Local\Degenerate Apps\LootDrop";
            foreach (var (page, file) in new[] { (Page.Welcome, "01-Welcome"), (Page.Options, "02-Options"), (Page.Installing, "03-Installing"), (Page.Done, "04-Done") })
            {
                if (page == Page.Installing) { bar.Value = 65; status.Text = "Adding shortcuts and the Installed apps entry."; log.Text = "Unpacking LootDrop.\nCopying program files.\nAdding shortcuts and the Installed apps entry."; }
                if (page == Page.Done) { installed = true; doneText.Text = "LootDrop is installed. Your collection and settings stay on this Windows account."; }
                Go(page);
                await Task.Delay(160);
                if (page == Page.Options)
                {
                    ((Control)Content!).UpdateLayout();
                    var left = back.TranslatePoint(default, (Visual)Content!)!.Value.X;
                    var right = next.TranslatePoint(default, (Visual)Content!)!.Value.X;
                    var expectedRight = ((Control)Content!).Bounds.Width - 30;
                    if (Math.Abs(right + next.Bounds.Width - expectedRight) > 1.5 || Math.Abs(back.Bounds.Width - 110) > 1.5 || Math.Abs(next.Bounds.Width - 110) > 1.5 || Math.Abs(right - left - 118) > 1.5)
                        throw new InvalidOperationException($"Unexpected footer widths {back.Bounds.Width}, {next.Bounds.Width}; left {left}, right start {right}, expected right edge {expectedRight}.");
                }
                Snap(file);
            }
            ExitCode = 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(uiTestFolder!, "preview-failure.txt"), ex.ToString());
            ExitCode = 1;
        }
        finally { Close(); }
    }

    private void Snap(string name)
    {
        if (Content is not Control root) return;
        root.UpdateLayout();
        var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(root.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(root.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(root);
        bitmap.Save(Path.Combine(uiTestFolder!, "setup-" + name + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>
    /// --ui-test &lt;folder&gt;: walks every page, takes over a fake Inno install, installs the real payload into the folder with
    /// redirected registry keys and shortcut folders, saves a PNG per page, uninstalls and writes setup-ui-result.txt (PASS or FAIL).
    /// </summary>
    private async Task RunUiTestAsync()
    {
        var result = Path.Combine(uiTestFolder!, "setup-ui-result.txt");
        var passed = false;
        try
        {
            void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException(what + "\n\nLog:\n" + log.Text); }
            await Task.Delay(400);
            Expect(existing != null && heading.Text!.StartsWith("Update", StringComparison.Ordinal), "The fake Inno install was not detected");
            Snap("1-welcome");
            await NextAsync(); Expect(startMenu.IsChecked == true && desktop.IsChecked == false, "Existing shortcuts were not detected");
            startup.IsChecked = true; await Task.Delay(150); Snap("2-options");
            Expect(page == Page.Options && back.IsVisible && (string?)next.Content == "Update", "Options page buttons are wrong");
            await NextAsync(); await Task.Delay(150); Snap("4-done");
            var folderPath = installedFolder;
            var exe = Path.Combine(folderPath, Installation.ExeName);
            Expect(page == Page.Done && installed && ExitCode == Installation.ExitSuccess, "Install did not complete");
            Expect(Installation.ProgramVersion(exe) == SetupVersion, "Installed LootDrop.exe is not version " + VersionText);
            Expect(!Directory.Exists(Path.Combine(folderPath, Installation.PortableDataFolder)), "The portable LootDrop-Data folder was installed");
            Expect(!Directory.EnumerateFiles(folderPath, "unins*").Any(), "Old Inno uninstaller files were left behind");
            Expect(Registry.CurrentUser.OpenSubKey(install.InnoUninstallKey) == null, "The old Inno Installed apps entry was left behind");
            Expect(Installation.ReadProgramFiles(folderPath)?.Contains(Installation.ExeName) == true, "The program-file list is missing");
            using (var key = Registry.CurrentUser.OpenSubKey(install.UninstallKey))
            {
                Expect(key != null, "No Installed apps entry");
                Expect(key!.GetValue("DisplayName") as string == "LootDrop" && key.GetValue("DisplayVersion") as string == VersionText && key.GetValue("Publisher") as string == Installation.Publisher, "Installed apps name, version or publisher is wrong");
                Expect(Installation.SameFolder((string)key.GetValue("InstallLocation")!, folderPath), "InstallLocation is wrong");
                Expect(key.GetValue("UninstallString") as string == "\"" + exe + "\" --uninstall" && key.GetValue("QuietUninstallString") as string == "\"" + exe + "\" --uninstall --quiet", "Uninstall command is wrong");
            }
            Expect(install.ExistingFolder() is { } found && Installation.SameFolder(found, folderPath), "Setup does not find its own install");
            Expect(File.Exists(install.StartMenuShortcut) && Shortcut.TargetOf(install.StartMenuShortcut) is { } link && link.Equals(exe, StringComparison.OrdinalIgnoreCase), "Start menu shortcut is missing or wrong");
            Expect(!File.Exists(install.LegacyStartMenuShortcut) && !File.Exists(install.DesktopShortcut), "Legacy Start link was not migrated or an opt-out desktop link was added");
            using (var run = Registry.CurrentUser.OpenSubKey(install.RunKey))
                Expect(run?.GetValue(Installation.RunValueName) as string == install.RunCommand(folderPath, inTray: true), "Start with Windows was not set to start in the tray, as its box says");
            install.Uninstall(folderPath, Path.Combine(uiTestFolder!, "trash"));
            Expect(!Directory.Exists(folderPath), "Uninstall left the install folder");
            Expect(install.ExistingFolder() == null && Registry.CurrentUser.OpenSubKey(install.UninstallKey) == null, "Uninstall left the Installed apps entry");
            Expect(!File.Exists(install.StartMenuShortcut) && !File.Exists(install.DesktopShortcut), "Uninstall left shortcuts");
            using (var run = Registry.CurrentUser.OpenSubKey(install.RunKey))
                Expect(run?.GetValue(Installation.RunValueName) == null, "Uninstall left Start with Windows");

            // The quiet update LootDrop's in-app updater runs (0.8.3 passes /SILENT /RELAUNCH=1), over another fake Inno install.
            var quiet = SetupOptions.Parse(new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/RELAUNCH=1" });
            Expect(quiet.Silent && quiet.Relaunch, "The old installer's update switches are not understood");
            var old = CreateFakeInnoInstall();
            silentTest = true; installed = false; installedFolder = ""; ExitCode = Installation.ExitCancelled;
            folder.Text = install.ExistingFolder(); desktop.IsChecked = true; startup.IsChecked = false;
            Go(Page.Installing); await InstallAsync();
            Expect(installed && ExitCode == Installation.ExitSuccess && Installation.SameFolder(installedFolder, old), "The quiet update did not complete");
            Expect(Installation.ProgramVersion(Path.Combine(old, Installation.ExeName)) == SetupVersion && !Directory.EnumerateFiles(old, "unins*").Any() &&
                Registry.CurrentUser.OpenSubKey(install.InnoUninstallKey) == null && install.ExistingFolder() is { } quietFound && Installation.SameFolder(quietFound, old),
                "The quiet update did not take over the Inno install");
            Expect(File.Exists(install.StartMenuShortcut) && !File.Exists(install.LegacyStartMenuShortcut) && !File.Exists(install.DesktopShortcut) && !install.StartsWithWindows(), "The quiet update changed the user's shortcuts or startup choice");
            install.Uninstall(old, Path.Combine(uiTestFolder!, "trash"));
            Expect(!Directory.Exists(old) && install.ExistingFolder() == null, "Uninstall after the quiet update did not clean up");
            // Exercise the new dedicated leaf without touching real Program Files, per-user data, or sibling app files.
            var fresh = Installation.ResolveSetupFolder(null, install.ExistingFolder(), uiTestFolder!);
            var peerFolder = Path.Combine(Path.GetDirectoryName(fresh)!, "PeerApp");
            var fixtureData = Path.Combine(uiTestFolder!, "LootDrop");
            Directory.CreateDirectory(peerFolder); Directory.CreateDirectory(fixtureData);
            var peerMarker = Path.Combine(peerFolder, "keep.txt");
            var dataMarker = Path.Combine(fixtureData, "library.json");
            File.WriteAllText(peerMarker, "peer files");
            File.WriteAllText(dataMarker, "unchanged library fixture");
            Expect(Path.GetRelativePath(uiTestFolder!, fresh) == Path.Combine("Degenerate Apps", "LootDrop"), "Fresh default is not the dedicated suite leaf");
            installed = false; installedFolder = ""; ExitCode = Installation.ExitCancelled;
            folder.Text = fresh; startMenu.IsChecked = true; desktop.IsChecked = false; startup.IsChecked = false;
            Go(Page.Installing); await InstallAsync();
            Expect(installed && ExitCode == Installation.ExitSuccess && Installation.SameFolder(installedFolder, fresh), "Fresh dedicated suite install failed");
            install.Uninstall(fresh, Path.Combine(uiTestFolder!, "trash-fresh"));
            Expect(!Directory.Exists(fresh) && File.ReadAllText(peerMarker) == "peer files" &&
                File.ReadAllText(dataMarker) == "unchanged library fixture", "Uninstall changed the shared parent, peer or fixture library");

            File.WriteAllText(result, "PASS: LootDrop Setup " + VersionText + ": welcome, options, installing and done pages; takeover of an Inno install; files, shortcuts, " +
                "start with Windows, Installed apps entry and uninstall; quiet in-app update with the old installer's switches, and fresh suite install/uninstall preserving peers and library (test registry keys and folders only).");
            passed = true;
        }
        catch (Exception ex) { File.WriteAllText(result, "FAIL: " + ex); }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\LootDrop-Tests", false); } catch (Exception) { }
            ExitCode = passed ? 0 : 1;
            Close();
        }
    }
#endif
}
