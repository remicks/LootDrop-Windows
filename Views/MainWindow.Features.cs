using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;

namespace LootDrop.Views;

// 0.8.0 features ported from RMPCS and RustyLlama: back navigation, auto-refresh pause and interval,
// refresh activity log, new-offer notifications, a global show/hide shortcut, tray click toggling,
// problem reports, in-app update installation, a portable data folder and first-run setup.
public partial class MainWindow
{
    private static readonly int[] RefreshIntervals = SetupWizardWindow.RefreshChoices;
    private readonly bool _backgroundWork;
    private readonly bool _hadSavedLibrary;
    private ActivityLogService _activity = null!;
    private int autoRefreshMinutes = 20;
    private bool autoRefreshPaused;
    private bool notifyNewOffers = true;
    private string showHotkey = "Ctrl+Alt+D";
    private bool? setupCompleted;
    private GlobalHotkey? _hotkey;
    private string _refreshTrigger = "Startup";
    private readonly List<string> _backHistory = new();
    private bool _goingBack;
    private NotificationWindow? _notification;

    /// <summary>The last notification text, for the isolated interface checks.</summary>
    public string? LastNotification { get; private set; }

    private void LoadFeatureOptions(LibraryState state)
    {
        autoRefreshMinutes = RefreshIntervals.Contains(state.AutoRefreshMinutes) ? state.AutoRefreshMinutes : 20;
        autoRefreshPaused = state.AutoRefreshPaused;
        notifyNewOffers = state.NotifyNewOffers;
        showHotkey = GlobalHotkey.Resolve(state.ShowHotkey).Text;
        setupCompleted = state.SetupCompleted;
    }

    private void StoreFeatureOptions(LibraryState state)
    {
        state.AutoRefreshMinutes = autoRefreshMinutes;
        state.AutoRefreshPaused = autoRefreshPaused;
        state.NotifyNewOffers = notifyNewOffers;
        state.ShowHotkey = showHotkey;
        state.SetupCompleted = setupCompleted;
    }

    private void InitializeFeatures()
    {
        _activity = new ActivityLogService(_library.DataDirectory);
        DataLocationText.Text = AppPaths.IsPortable ? "SAVED WITH THIS PORTABLE COPY" : "SAVED ON THIS PC";
        if (AppPaths.IsPortable) ToolTip.SetTip(DataLocationText, "Portable mode: your collection is in the LootDrop-Data folder next to LootDrop.exe.");

        updatingSettingsControls = true;
        AutoRefreshBox.SelectedIndex = Array.IndexOf(RefreshIntervals, autoRefreshMinutes);
        AutoRefreshPausedCheck.IsChecked = autoRefreshPaused;
        NotifyNewOffersCheck.IsChecked = notifyNewOffers;
        ShowHotkeyBox.ItemsSource = GlobalHotkey.Choices;
        ShowHotkeyBox.SelectedItem = GlobalHotkey.Resolve(showHotkey);
        updatingSettingsControls = false;
        AutoRefreshBox.SelectionChanged += (_, _) => FeatureOptions_Changed();
        AutoRefreshPausedCheck.IsCheckedChanged += (_, _) => FeatureOptions_Changed();
        NotifyNewOffersCheck.IsCheckedChanged += (_, _) => FeatureOptions_Changed();
        ShowHotkeyBox.SelectionChanged += (_, _) => { if (!updatingSettingsControls && _isReady) { showHotkey = (ShowHotkeyBox.SelectedItem as HotkeyChoice)?.Text ?? showHotkey; ApplyHotkey(); SaveLibrary(); } };
        ApplyAutoRefresh();

        // Back: Alt+Left, the keyboard Back key and the mouse Back button (RMPCS). It only changes pages.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if ((e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) || e.Key == Key.BrowserBack) { if (GoBack()) e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsXButton1Pressed && GoBack()) e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        Opened += (_, _) =>
        {
            ApplyHotkey();
            if (_backgroundWork && !launchHidden) Dispatcher.UIThread.Post(() => _ = OfferFirstRunAsync(), DispatcherPriority.Background);
        };
        Closed += (_, _) => { _hotkey?.Dispose(); _hotkey = null; _notification?.Close(); };
        RefreshInstallAvailability();
    }

    private void FeatureOptions_Changed()
    {
        if (!_isReady || updatingSettingsControls) return;
        autoRefreshMinutes = RefreshIntervals[Math.Clamp(AutoRefreshBox.SelectedIndex, 0, RefreshIntervals.Length - 1)];
        autoRefreshPaused = AutoRefreshPausedCheck.IsChecked == true;
        notifyNewOffers = NotifyNewOffersCheck.IsChecked == true;
        ApplyAutoRefresh();
        SaveLibrary();
    }

    // ---------- Back navigation ----------

    private void RecordNavigation(string from, string to)
    {
        if (_goingBack || from == to) return;
        _backHistory.Add(from);
        if (_backHistory.Count > 50) _backHistory.RemoveAt(0);
    }

    public bool GoBack()
    {
        if (_backHistory.Count == 0) return false;
        var previous = _backHistory[^1];
        _backHistory.RemoveAt(_backHistory.Count - 1);
        _goingBack = true;
        try { NavigateTo(previous); } finally { _goingBack = false; }
        return true;
    }

    // ---------- Automatic refresh ----------

    private void ApplyAutoRefresh()
    {
        _autoRefresh.Interval = TimeSpan.FromMinutes(autoRefreshMinutes);
        if (_backgroundWork) { if (autoRefreshPaused) _autoRefresh.Stop(); else { _autoRefresh.Stop(); _autoRefresh.Start(); } }
        AutoRefreshToggleButton.Content = autoRefreshPaused ? "Paused · Resume auto-refresh" : $"Auto-refresh {IntervalText(autoRefreshMinutes)} · Pause";
        (Application.Current as App)?.SetPauseMenu(autoRefreshPaused);
        UpdateTrayStatus();
    }

    private static string IntervalText(int minutes) => minutes == 60 ? "hourly" : $"{minutes} min";
    private string AutoRefreshDescription => autoRefreshPaused ? "Auto-refresh is paused." : $"Auto-refresh every {(autoRefreshMinutes == 60 ? "hour" : autoRefreshMinutes + " minutes")}.";

    public void ToggleAutoRefreshPause()
    {
        autoRefreshPaused = !autoRefreshPaused;
        updatingSettingsControls = true; AutoRefreshPausedCheck.IsChecked = autoRefreshPaused; updatingSettingsControls = false;
        ApplyAutoRefresh();
        SaveLibrary();
    }

    private void AutoRefreshToggle_Click(object? sender, RoutedEventArgs e) => ToggleAutoRefreshPause();

    // ---------- Activity log ----------

    private void RecordActivity(string trigger, int offers, int newOffers, IEnumerable<FeedResult> feeds)
    {
        try { _activity.Add(new RefreshActivity { StartedUtc = DateTime.UtcNow, Trigger = trigger, Offers = offers, NewOffers = newOffers, Feeds = feeds.ToList() }); }
        catch (Exception ex) { Debug.WriteLine($"Activity log not saved: {ex.Message}"); }
        if (currentSection == "settings" && _settingsCategory == "activity") RefreshActivityPanel();
    }

    private void RefreshActivityPanel()
    {
        var entries = _activity.Load().Take(30).ToArray();
        ActivityList.ItemsSource = entries;
        ActivityEmptyText.IsVisible = entries.Length == 0;
        ClearActivityButton.IsEnabled = entries.Length > 0;
        var reports = ProblemReporter.List();
        ProblemReportsText.Text = reports.Count == 0 ? "No problem reports. Nothing has gone wrong so far."
            : $"{reports.Count} saved: " + string.Join(", ", reports.Take(5).Select(r => r.Name)) + (reports.Count > 5 ? ", …" : "");
        DeleteReportsButton.IsEnabled = reports.Count > 0;
    }

    private void ClearActivity_Click(object? sender, RoutedEventArgs e)
    {
        try { _activity.Clear(); } catch (Exception ex) { StatusText.Text = "Activity could not be cleared: " + ex.Message; }
        RefreshActivityPanel();
    }

    private void OpenReports_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ProblemReporter.Directory);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { ProblemReporter.Directory }, UseShellExecute = false });
        }
        catch (Exception ex) { ProblemReportsText.Text = "Could not open the folder: " + ex.Message; }
    }

    private void DeleteReports_Click(object? sender, RoutedEventArgs e)
    {
        var deleted = ProblemReporter.DeleteAll();
        RefreshActivityPanel();
        ProblemReportsText.Text = $"Deleted {deleted} {(deleted == 1 ? "report" : "reports")}.";
    }

    // ---------- New-offer notifications ----------

    private void NotifyNewOffers(int count, IReadOnlyList<string> titles)
    {
        if (!notifyNewOffers || count <= 0) return;
        LastNotification = NotificationWindow.Headline(count) + "\n" + NotificationWindow.Body(titles, count);
        if (!_backgroundWork || !QuietTime.IsGoodMoment()) return;
        try
        {
            _notification?.Close();
            _notification = new NotificationWindow(count, titles, Resources, FontFamily, Icon, () => { RestoreFromTray(); NavigateTo("discover"); });
            _notification.Closed += (_, _) => _notification = null;
            _notification.Show();
        }
        catch (Exception ex) { Debug.WriteLine($"Notification not shown: {ex.Message}"); }
    }

    // ---------- Global shortcut and tray toggling ----------

    private void ApplyHotkey()
    {
        var choice = GlobalHotkey.Resolve(showHotkey);
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle()?.HandleDescriptor != "HWND")
        { HotkeyStatusText.Text = "Global shortcuts need the Windows desktop build."; return; }
        try
        {
            _hotkey ??= new GlobalHotkey(this, ToggleFromTray);
            var problem = _hotkey.Set(choice);
            HotkeyStatusText.Text = problem ?? (choice.VirtualKey == 0 ? "No shortcut." : $"Press {choice.Text} anywhere to show or hide LootDrop.");
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or InvalidOperationException) { HotkeyStatusText.Text = ex.Message; }
    }

    /// <summary>Tray icon click and the global shortcut: hide a visible window, otherwise bring it back.</summary>
    public void ToggleFromTray()
    {
        if (IsVisible && WindowState != WindowState.Minimized && IsActive) HideToTray();
        else RestoreFromTray();
    }

    // ---------- In-app update installation ----------

    private void RefreshInstallAvailability()
    {
        var setup = InstallableSetup();
        InstallUpdateButton.IsEnabled = setup != null && _updateWork == null;
        InstallUpdateNote.Text = AppPaths.IsInstalled
            ? "Install update keeps your collection and settings. LootDrop closes during installation and reopens afterwards."
            : "This is a portable or unzipped copy, so updates are downloaded rather than installed. Extract the new portable ZIP over this one; a LootDrop-Data folder is kept.";
    }

    private UpdateAsset? InstallableSetup() =>
        AppPaths.IsInstalled && _availableUpdate != null && UpdateService.IsNewer(_availableUpdate, UpdateService.CurrentVersion)
            ? _availableUpdate.Assets.FirstOrDefault(a => a.Name.EndsWith("-Setup.exe", StringComparison.Ordinal)) : null;

    /// <summary>Fixed installer switches: no prompts, close LootDrop if needed, reopen it afterwards.</summary>
    public static IReadOnlyList<string> InstallerArguments { get; } = new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/RELAUNCH=1" };

    private async void InstallUpdate_Click(object? sender, RoutedEventArgs e)
    {
        var release = _availableUpdate; var asset = InstallableSetup();
        if (_updateWork != null || release == null || asset == null) return;
        if (!await ConfirmInstallAsync(release, asset)) return;
        _updateWork = new CancellationTokenSource();
        CheckUpdatesButton.IsEnabled = IncludePrereleasesCheck.IsEnabled = DownloadUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = false;
        CancelUpdateButton.IsEnabled = true;
        try
        {
            var folder = Path.Combine(AppPaths.DataRoot, "Updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var progress = new Progress<int>(p => { if (_updateWork != null) UpdateStatusText.Text = $"Downloading {asset.Name}: {p}% · SHA-256 is checked before anything runs."; });
            var path = await _updateService.DownloadAsync(release, asset, folder, _updateWork.Token, progress);
            UpdateStatusText.Text = "SHA-256 verified. Starting the installer; LootDrop will close and reopen.";
            var start = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = folder };
            foreach (var argument in InstallerArguments) start.ArgumentList.Add(argument);
            Process.Start(start);
            CaptureWindowPlacement(); SaveLibrary(); AllowExit();
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
        catch (OperationCanceledException) { UpdateStatusText.Text = "Update cancelled. Nothing was installed."; }
        catch (Exception) { UpdateStatusText.Text = "The update could not be installed. Nothing was changed; try again, or use Download and install it yourself."; }
        finally
        {
            _updateWork?.Dispose(); _updateWork = null;
            CheckUpdatesButton.IsEnabled = IncludePrereleasesCheck.IsEnabled = true; CancelUpdateButton.IsEnabled = false;
            DownloadUpdateButton.IsEnabled = _availableUpdate?.Assets.Count > 0;
            RefreshInstallAvailability();
        }
    }

    private async Task<bool> ConfirmInstallAsync(UpdateRelease release, UpdateAsset asset)
    {
        var dialog = new Window { Title = "Install LootDrop " + release.Tag + "?", Width = 500, Height = 250, CanResize = false,
            CanMinimize = false, CanMaximize = false, ShowInTaskbar = false, Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant,
            Background = Resources["AppBackgroundBrush"] as IBrush, Foreground = Resources["PrimaryTextBrush"] as IBrush, FontFamily = FontFamily };
        var install = new Button { Content = "Install and restart", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        install.Click += (_, _) => dialog.Close(true); cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
        {
            new TextBlock { Text = $"Install LootDrop {release.Tag}{(release.Prerelease ? " (tester prerelease)" : "")}?", FontWeight = FontWeight.Bold, FontSize = 16 },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"LootDrop downloads {asset.Name} ({asset.Size / 1048576.0:0.#} MB) from GitHub, checks its SHA-256, then closes, installs it and reopens. Your collection and settings are kept. This is an unsigned build, so Windows SmartScreen may ask you to confirm." },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { cancel, install } }
        }};
        return await dialog.ShowDialog<bool>(this);
    }

    // ---------- First run and portable data ----------

    private SetupChoices CurrentSetupChoices() => new(
        themeName.Equals("Custom", StringComparison.OrdinalIgnoreCase) ? customThemeBasePreset : themeName, _fontKey,
        selectedPlatforms.ToArray(), selectedStores.ToArray(), minimizeToTray, closeToTray, startWithWindows, notifyNewOffers, autoRefreshMinutes);

    /// <summary>A brand-new library, or one where setup was postponed with Later, gets the setup wizard.</summary>
    private bool NeedsSetup => !_hadSavedLibrary || setupCompleted == false;

    private async Task OfferFirstRunAsync()
    {
        if (NeedsSetup) await RunSetupWizardAsync();
    }

    private async void RunSetup_Click(object? sender, RoutedEventArgs e) => await RunSetupWizardAsync();

    public async Task RunSetupWizardAsync()
    {
        var wizard = new SetupWizardWindow(CurrentSetupChoices(), Resources, FontFamily, Icon) { RequestedThemeVariant = RequestedThemeVariant };
        var choices = await wizard.ShowDialog<SetupChoices?>(this);
        if (choices == null) { if (setupCompleted != true) { setupCompleted = false; SaveLibrary(); } return; }
        ApplySetupChoices(choices);
    }

    /// <summary>Applies the wizard through the same controls Settings uses, so every save path is reused.</summary>
    private void ApplySetupChoices(SetupChoices choices)
    {
        ApplyTheme(ThemeCatalog.Presets.ContainsKey(choices.Theme) ? choices.Theme : "Purple", customAccentHex, save: false);
        FontChoiceBox.SelectedItem = FontCatalog.Resolve(choices.FontKey);
        selectedPlatforms.Clear(); foreach (var p in choices.Platforms.Where(IsKnownPlatform)) selectedPlatforms.Add(p);
        selectedStores.Clear(); foreach (var s in choices.Stores.Where(s => IsKnownStore(s) && s != "All")) selectedStores.Add(s);
        RememberFiltersCheck.IsChecked = selectedPlatforms.Count > 0 || selectedStores.Count > 0 || rememberFiltersOnLaunch;
        MinimizeToTrayCheck.IsChecked = choices.MinimizeToTray;
        CloseToTrayCheck.IsChecked = choices.CloseToTray;
        if (_backgroundWork) StartWithWindowsCheck.IsChecked = choices.StartWithWindows;
        NotifyNewOffersCheck.IsChecked = choices.NotifyNewOffers;
        AutoRefreshBox.SelectedIndex = Math.Max(0, Array.IndexOf(RefreshIntervals, choices.RefreshMinutes));
        setupCompleted = true;
        SaveLibrary();
        ApplyFilters();
    }

}

/// <summary>
/// Copies an installed collection into a portable data folder, rewriting managed wallpaper paths. It runs
/// before the main window loads (see App), so nothing in memory can overwrite the copied library.
/// </summary>
public static class PortableMigration
{
    /// <summary>A new, empty portable copy on a PC that already has an installed collection.</summary>
    public static bool ShouldOffer(bool portable, string dataRoot, string localRoot) =>
        portable && !File.Exists(Path.Combine(dataRoot, "library.json")) && File.Exists(Path.Combine(localRoot, "library.json"));

    public static void Copy(string sourceRoot, string targetRoot)
    {
        SafeLocalFiles.Check(sourceRoot, targetRoot);
        var library = new LocalLibraryService(sourceRoot).Load();
        foreach (var folder in new[] { "Backgrounds", "Backups" })
        {
            var from = Path.Combine(sourceRoot, folder);
            if (!Directory.Exists(from) || new DirectoryInfo(from).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var to = Path.Combine(targetRoot, folder);
            Directory.CreateDirectory(to);
            foreach (var file in new DirectoryInfo(from).GetFiles().Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                file.CopyTo(Path.Combine(to, file.Name), overwrite: false);
        }
        string Move(string path) => string.IsNullOrEmpty(path) ? path
            : Path.GetFullPath(path).StartsWith(Path.Combine(sourceRoot, "Backgrounds") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(targetRoot, "Backgrounds", Path.GetFileName(path)) : "";
        library.ThemeBackgroundPath = Move(library.ThemeBackgroundPath);
        foreach (var theme in library.CustomThemes) theme.BackgroundPath = Move(theme.BackgroundPath);
        library.SetupCompleted = true;
        // Device-only window placement belongs to the other copy's display layout.
        library.WindowPixelWidth = library.WindowPixelHeight = 0;
        new LocalLibraryService(targetRoot).Save(library);
    }
}
