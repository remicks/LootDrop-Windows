using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LootDrop.Services;

namespace LootDrop.Views;

// Navigation and quality-of-life options ported from RMPCS 0.14.11–0.14.16 and RustyLlama 0.1.15:
// resizable navigation, remembered window placement, taskbar/exit options, footer window actions,
// tray update checks, a tray status badge and per-page descriptions.
public partial class MainWindow
{
    private double navigationWidth = NavigationLayout.DefaultWidth;
    private bool rememberWindow = true;
    private bool showTaskbarButton = true;
    private bool confirmExit;
    private PixelRect? savedWindowRect;
    private bool savedWindowMaximized;
    private PixelRect? lastNormalRect;
    private bool exitPromptOpen;
    private bool trayRefreshing;
    private int newOfferCount;
    private HashSet<string>? knownLiveOffers;
    private IReadOnlyCollection<string> failedFeeds = Array.Empty<string>();

    /// <summary>The current tray tooltip; exposed for the isolated interface checks.</summary>
    public string TrayStatusTip { get; private set; } = TrayStatus.Tip(false, 0, Array.Empty<string>());
    public TrayLook TrayStatusLook { get; private set; } = TrayLook.Ready;

    private void LoadWindowOptions(LibraryState state)
    {
        navigationWidth = NavigationLayout.Width(state.NavigationWidth);
        rememberWindow = state.RememberWindow;
        showTaskbarButton = state.ShowTaskbarButton;
        confirmExit = state.ConfirmExit;
        savedWindowMaximized = state.WindowMaximized;
        savedWindowRect = state.WindowPixelWidth > 0 && state.WindowPixelHeight > 0 && state.WindowPixelWidth <= 32768 && state.WindowPixelHeight <= 32768
            ? new PixelRect(state.WindowX, state.WindowY, state.WindowPixelWidth, state.WindowPixelHeight) : null;
    }

    private void StoreWindowOptions(LibraryState state)
    {
        state.NavigationWidth = navigationWidth;
        state.RememberWindow = rememberWindow;
        state.ShowTaskbarButton = showTaskbarButton;
        state.ConfirmExit = confirmExit;
        var rect = rememberWindow ? savedWindowRect : null;
        state.WindowMaximized = rememberWindow && savedWindowMaximized;
        state.WindowX = rect?.X ?? 0; state.WindowY = rect?.Y ?? 0;
        state.WindowPixelWidth = rect?.Width ?? 0; state.WindowPixelHeight = rect?.Height ?? 0;
    }

    private void InitializeWindowOptions()
    {
        var version = UpdateService.CurrentVersionText;
        FooterVersionText.Text = "v" + version;
        ToolTip.SetTip(FooterVersionText, "LootDrop for Windows " + version + " · Degenerates Inc.");
        HelpVersionText.Text = "LootDrop version 2 · Windows · " + version;

        updatingSettingsControls = true;
        RememberWindowCheck.IsChecked = rememberWindow;
        ShowTaskbarButtonCheck.IsChecked = showTaskbarButton;
        ConfirmExitCheck.IsChecked = confirmExit;
        updatingSettingsControls = false;
        foreach (var check in new[] { RememberWindowCheck, ShowTaskbarButtonCheck, ConfirmExitCheck })
            check.IsCheckedChanged += (_, _) => WindowOptions_Changed();
        ApplyTaskbarPreference();
        UpdateNavigationWidthText();

        NavigationSplitter.DragCompleted += (_, _) => CaptureNavigationWidth();
        NavigationSplitter.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right) CaptureNavigationWidth(); };

        RestoreWindowPlacement();
        PositionChanged += (_, _) => TrackNormalBounds();
        SizeChanged += (_, _) => TrackNormalBounds();
        Activated += (_, _) => { if (newOfferCount > 0) { newOfferCount = 0; UpdateTrayStatus(); } };
        Closed += (_, _) => (Application.Current as App)?.SetTrayStatus(TrayLook.Ready, TrayStatus.Tip(false, 0, Array.Empty<string>()));
        if (Screens is { } screens) screens.Changed += (_, _) => Dispatcher.UIThread.Post(KeepWindowReachable, DispatcherPriority.Background);
    }

    // ---------- Resizable navigation ----------

    private void CaptureNavigationWidth()
    {
        if (_dockAppearance || sidebarCollapsed || ShellGrid.ColumnDefinitions.Count != 3) return;
        var column = ShellGrid.ColumnDefinitions[sidebarRight ? 2 : 0];
        navigationWidth = NavigationLayout.Width(column.ActualWidth);
        ApplySidebarLayout();
        UpdateNavigationWidthText();
        SaveLibrary();
    }

    private void ResetNavigationWidth_Click(object? sender, RoutedEventArgs e)
    {
        navigationWidth = NavigationLayout.DefaultWidth;
        ApplySidebarLayout();
        UpdateNavigationWidthText();
        SaveLibrary();
    }

    private void UpdateNavigationWidthText() =>
        NavigationWidthText.Text = $"Navigation width: {navigationWidth:0} px. Drag the divider beside the navigation, or focus it and use the Left and Right arrow keys ({NavigationLayout.MinimumWidth:0}–{NavigationLayout.MaximumWidth:0} px).";

    private void ApplyNavigationColumns()
    {
        var width = sidebarCollapsed ? NavigationLayout.CompactWidth : navigationWidth;
        var nav = new ColumnDefinition(width, GridUnitType.Pixel);
        if (!sidebarCollapsed) { nav.MinWidth = NavigationLayout.MinimumWidth; nav.MaxWidth = NavigationLayout.MaximumWidth; }
        var divider = new ColumnDefinition(sidebarCollapsed ? 0 : NavigationLayout.DividerWidth, GridUnitType.Pixel);
        var main = new ColumnDefinition(1, GridUnitType.Star);
        var columns = new ColumnDefinitions();
        if (sidebarRight) { columns.Add(main); columns.Add(divider); columns.Add(nav); }
        else { columns.Add(nav); columns.Add(divider); columns.Add(main); }
        ShellGrid.ColumnDefinitions = columns;
        Grid.SetColumn(SidebarPanel, sidebarRight ? 2 : 0);
        Grid.SetColumn(NavigationSplitter, 1);
        Grid.SetColumn(MainArea, sidebarRight ? 0 : 2);
        NavigationSplitter.IsVisible = !sidebarCollapsed;
        // The footer keeps the same insets as the menu so icons line up in both modes.
        SidebarFooter.Margin = sidebarCollapsed ? new Thickness(8, 4, 8, 8) : new Thickness(12, 4, 12, 8);
        FooterVersionText.HorizontalAlignment = sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        ConfigureFooterActions();
    }

    // Sidebar and Quit share one row so the footer does not push menu items out of view.
    // Compact navigation stacks them as icons; narrow widths drop the labels.
    private void ConfigureFooterActions()
    {
        var stacked = sidebarCollapsed;
        var labels = !sidebarCollapsed && navigationWidth >= 200;
        FooterActions.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "*,*");
        // Row 0 holds the Update button, shown only when an update is available (0.8.3).
        FooterActions.RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto,Auto" : "Auto,Auto");
        Grid.SetColumnSpan(NavUpdateButton, stacked ? 1 : 2);
        NavUpdateButton.Height = 36; NavUpdateButton.Padding = new Thickness(4, 0); NavUpdateButton.Margin = new Thickness(3, 0);
        NavUpdateButton.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetRow(NavDockButton, 1);
        Grid.SetColumn(NavQuitButton, stacked ? 0 : 1);
        Grid.SetRow(NavQuitButton, stacked ? 2 : 1);
        SetUpdateButtonText();
        foreach (var (button, icon, label) in new[] { (NavDockButton, "⇥", "Sidebar"), (NavQuitButton, "✕", "Quit") })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.Height = 36; button.Padding = new Thickness(4, 0); button.Margin = new Thickness(3, 0);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
            if (labels) line.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            button.Content = line;
        }
    }

    // ---------- Window placement, taskbar and exit ----------

    private void WindowOptions_Changed()
    {
        if (!_isReady || updatingSettingsControls) return;
        rememberWindow = RememberWindowCheck.IsChecked == true;
        showTaskbarButton = ShowTaskbarButtonCheck.IsChecked == true;
        confirmExit = ConfirmExitCheck.IsChecked == true;
        if (rememberWindow) CaptureWindowPlacement();
        ApplyTaskbarPreference();
        SaveLibrary();
    }

    private void ApplyTaskbarPreference()
    {
        // Without a taskbar button a minimized window would be unreachable, so it always goes to the tray.
        if (IsVisible) ShowInTaskbar = showTaskbarButton;
        MinimizeToTrayCheck.IsEnabled = showTaskbarButton;
        ToolTip.SetTip(MinimizeToTrayCheck, showTaskbarButton ? null : "Always on while the taskbar button is hidden.");
    }

    private bool MinimizeGoesToTray => minimizeToTray || !showTaskbarButton;

    private IReadOnlyList<PixelRect> WorkAreas()
    {
        try { return Screens?.All.Select(s => s.WorkingArea).Where(a => a.Width > 0 && a.Height > 0).ToArray() ?? Array.Empty<PixelRect>(); }
        catch (Exception) { return Array.Empty<PixelRect>(); }
    }

    private void RestoreWindowPlacement()
    {
        if (!rememberWindow || savedWindowRect is not { } saved) { FitDefaultPlacement(); return; }
        // Best effort: a display change or refused placement must never stop LootDrop from opening.
        try
        {
            var minimum = new PixelSize((int)Math.Ceiling(MinWidth * DesktopScaling), (int)Math.Ceiling(MinHeight * DesktopScaling));
            if (WindowPlacement.Fit(saved, WorkAreas(), minimum) is not { } fitted) { FitDefaultPlacement(); return; }
            var scale = Screens?.ScreenFromBounds(fitted)?.Scaling ?? DesktopScaling;
            if (!(scale > 0)) scale = 1;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = fitted.Position;
            Width = Math.Max(MinWidth, fitted.Width / scale);
            Height = Math.Max(MinHeight, fitted.Height / scale);
            lastNormalRect = fitted;
            if (savedWindowMaximized) WindowState = WindowState.Maximized;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Window placement skipped: {ex.Message}"); }
    }

    // With nothing remembered (first launch, Remember turned off, or a lost display), open at the default
    // size shrunk to fit above the taskbar and centered on the primary display.
    private void FitDefaultPlacement()
    {
        try
        {
            var screen = Screens?.Primary;
            if (screen is not { WorkingArea: { Width: > 0, Height: > 0 } area }) return;
            var scale = screen.Scaling > 0 ? screen.Scaling : 1;
            PixelSize ToPixels(double w, double h) => new((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale));
            var fitted = WindowPlacement.FitDefault(ToPixels(Width, Height), area, ToPixels(MinWidth, MinHeight), (int)Math.Round(16 * scale));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = fitted.Position;
            Width = fitted.Width / scale;
            Height = fitted.Height / scale;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Default placement skipped: {ex.Message}"); }
    }

    private void TrackNormalBounds()
    {
        if (_dockAppearance || !IsVisible || WindowState != WindowState.Normal) return;
        try
        {
            var scale = DesktopScaling > 0 ? DesktopScaling : 1;
            lastNormalRect = new PixelRect(Position, PixelSize.FromSize(ClientSize, scale));
        }
        catch (Exception) { }
    }

    private void CaptureWindowPlacement()
    {
        if (!rememberWindow) return;
        if (_dockAppearance)
        {
            // Remember the normal window behind the docked sidebar, not the docked strip.
            var scale = DesktopScaling > 0 ? DesktopScaling : 1;
            if (_normalSize.Width > 0 && _normalSize.Height > 0)
                savedWindowRect = new PixelRect(_normalPosition, PixelSize.FromSize(_normalSize, scale));
            savedWindowMaximized = _normalState == WindowState.Maximized;
            return;
        }
        if (WindowState == WindowState.Minimized || !IsVisible) return;
        if (WindowState == WindowState.Normal) TrackNormalBounds();
        savedWindowMaximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
        if (lastNormalRect is { } rect) savedWindowRect = rect;
    }

    private void KeepWindowReachable()
    {
        if (_dockAppearance || !IsVisible || WindowState != WindowState.Normal) return;
        try
        {
            var areas = WorkAreas();
            var scale = DesktopScaling > 0 ? DesktopScaling : 1;
            var current = new PixelRect(Position, PixelSize.FromSize(ClientSize, scale));
            if (areas.Count == 0 || WindowPlacement.IsReachable(current, areas)) return;
            var primary = Screens?.Primary?.WorkingArea ?? areas[0];
            var fitted = WindowPlacement.Fit(new PixelRect(primary.X + 40, primary.Y + 40, current.Width, current.Height), new[] { primary },
                new PixelSize((int)(MinWidth * scale), (int)(MinHeight * scale)));
            if (fitted is { } rect) { Position = rect.Position; Width = rect.Width / scale; Height = rect.Height / scale; }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Window refit skipped: {ex.Message}"); }
    }

    /// <summary>Quits LootDrop completely, asking first when the user turned that on.</summary>
    public async Task RequestExitAsync()
    {
        if (exitPromptOpen) return;
        if (confirmExit)
        {
            exitPromptOpen = true;
            try
            {
                if (!IsVisible || WindowState == WindowState.Minimized) RestoreFromTray();
                if (!await ConfirmExitAsync()) return;
            }
            finally { exitPromptOpen = false; }
        }
        CaptureWindowPlacement();
        SaveLibrary();
        AllowExit();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        else Close();
    }

    private async Task<bool> ConfirmExitAsync() => await CreateExitDialog().ShowDialog<bool>(this);

    // A plain confirmation: no minimize/maximize, no separate taskbar entry, and the themed LootDrop icon.
    private Window CreateExitDialog()
    {
        var dialog = new Window { Title = "Quit LootDrop?", Width = 440, Height = 190, CanResize = false,
            CanMinimize = false, CanMaximize = false, ShowInTaskbar = false, Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant,
            Background = Resources["AppBackgroundBrush"] as IBrush, Foreground = Resources["PrimaryTextBrush"] as IBrush, FontFamily = FontFamily };
        var quit = new Button { Content = "Quit LootDrop", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        quit.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children =
        {
            new TextBlock { Text = "Quit LootDrop?", FontWeight = FontWeight.Bold, FontSize = 16 },
            new TextBlock { Text = "LootDrop will stop checking for offers until you open it again. Your collection is saved on this PC.", TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { cancel, quit } }
        }};
        return dialog;
    }

    private async void FooterQuit_Click(object? sender, RoutedEventArgs e) => await RequestExitAsync();

    private void FooterDock_Click(object? sender, RoutedEventArgs e)
    {
        if (!DockEnableCheck.IsEnabled) { StatusText.Text = "Desktop sidebar mode is available in the Windows desktop build."; return; }
        DockEnableCheck.IsChecked = true; // Applies, saves and reports through the existing dock preferences.
    }

    // ---------- Tray: update checks and status ----------

    public async Task CheckForUpdatesFromTrayAsync()
    {
        RestoreFromTray();
        NavigateTo("settings");
        SelectSettingsCategory("updates");
        await CheckForUpdatesAsync(); // Downloads still need the user's explicit choice in Updates.
    }

    private void SetTrayRefreshing(bool value) { trayRefreshing = value; UpdateTrayStatus(); }

    /// <summary>
    /// Records which feeds failed, counts offers that are new since the previous refresh, marks the tray and
    /// notifies when they arrived while LootDrop was out of sight. Returns the number of new offers.
    /// </summary>
    private int RecordRefreshResult(IEnumerable<string> liveKeys, IReadOnlyCollection<string> failed, IReadOnlyDictionary<string, string>? titles)
    {
        failedFeeds = failed.ToArray();
        var keys = liveKeys.ToHashSet(StringComparer.Ordinal);
        var added = 0;
        if (knownLiveOffers != null)
        {
            var newKeys = keys.Where(k => !knownLiveOffers.Contains(k)).ToArray();
            added = newKeys.Length;
            var outOfSight = !IsVisible || !IsActive || WindowState == WindowState.Minimized;
            if (added > 0 && outOfSight)
            {
                newOfferCount += added;
                var names = newKeys.Select(k => titles != null && titles.TryGetValue(k, out var t) ? t : "").Where(t => t.Length > 0).ToArray();
                if (!IsVisible || WindowState == WindowState.Minimized) NotifyNewOffers(added, names);
            }
            knownLiveOffers.UnionWith(keys);
        }
        else knownLiveOffers = keys; // The first refresh only sets the baseline.
        UpdateTrayStatus();
        return added;
    }

    private void UpdateTrayStatus()
    {
        TrayStatusLook = TrayStatus.For(trayRefreshing, newOfferCount, failedFeeds, autoRefreshPaused);
        TrayStatusTip = TrayStatus.Tip(trayRefreshing, newOfferCount, failedFeeds, autoRefreshPaused);
        (Application.Current as App)?.SetTrayStatus(TrayStatusLook, TrayStatusTip);
    }

    // ---------- Page descriptions ----------

    private static string PageDescriptionFor(string section) => section switch
    {
        "wishlist" => "Offers you saved to come back to. They stay on this PC even after a giveaway leaves the feeds.",
        "claimed" => "Games you marked as claimed. LootDrop cannot see your store accounts, so this is your own record.",
        "all" => "Every loaded, cached and saved offer, including expired and hidden ones.",
        "valuable" => "Live giveaways sorted by advertised retail value, highest first.",
        "recent" => "Live giveaways sorted by when the provider published them, newest first.",
        _ => "Live giveaways from every feed that are open and still free to claim."
    };
}
