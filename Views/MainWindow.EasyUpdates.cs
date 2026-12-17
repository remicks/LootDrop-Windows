using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;

namespace LootDrop.Views;

// 0.8.3: updates as easy as RustyLlama's. A quiet daily check, an Update button in the navigation footer and a
// tray popup when one is out, and Install update that downloads, checks SHA-256, installs and restarts in one
// step, for installed copies (the installer) and portable copies (replacing LootDrop.exe in place).
public partial class MainWindow
{
    public static readonly TimeSpan AutomaticCheckInterval = TimeSpan.FromHours(20);
    /// <summary>How often a running LootDrop (in the tray too) looks whether the quiet daily check is due.</summary>
    public static readonly TimeSpan AutomaticCheckPoll = TimeSpan.FromHours(1);
    private readonly DispatcherTimer _updateCheckTimer = new() { Interval = AutomaticCheckPoll };
    private bool lastCheckSucceeded;
    private int quietCheckFailures;
    private DateTime? lastQuietFailureUtc;
    private bool includePrereleases;
    /// <summary>The <see cref="LibraryState.UpdateChannelVersion"/> this version writes: the saved channel is the user's own choice.</summary>
    public const int CurrentUpdateChannelVersion = 1;
    private bool channelMovedToStable;
    private bool checkUpdatesAutomatically = true;
    private DateTime? lastUpdateCheckUtc;
    private string updatingFrom = "", updatingTo = "";
    private string? _notifiedUpdateTag;

    /// <summary>Program folder and path used for portable self-updates; the checks point these at fixtures.</summary>
    internal string AppFolder { get; set; } = AppContext.BaseDirectory;
    internal string? AppExePath { get; set; } = Environment.ProcessPath;
    internal bool? InstalledCopyOverride { get; set; }
    internal Func<string, Version?>? PortableVersionReader { get; set; }
    private bool IsInstalledCopy => InstalledCopyOverride ?? (_backgroundWork && AppPaths.IsInstalled);

    /// <summary>The last update announcement, for the isolated interface checks.</summary>
    public string? LastUpdateNotice { get; private set; }

    /// <summary>
    /// Once per library: a library saved while tester prereleases were the default can't tell that default from a choice, so it moves
    /// to stable releases. Returns true when it was on the tester channel, so LootDrop can say so. Later choices are kept.
    /// </summary>
    public static bool MoveToStableChannel(LibraryState state)
    {
        if (state.UpdateChannelVersion >= CurrentUpdateChannelVersion) return false;
        var moved = state.IncludePrereleases;
        state.IncludePrereleases = false;
        state.UpdateChannelVersion = CurrentUpdateChannelVersion;
        return moved;
    }

    private void LoadUpdateOptions(LibraryState state)
    {
        channelMovedToStable = MoveToStableChannel(state);
        includePrereleases = state.IncludePrereleases;
        checkUpdatesAutomatically = state.CheckUpdatesAutomatically;
        lastUpdateCheckUtc = state.LastUpdateCheckUtc;
        updatingFrom = state.UpdatingFrom ?? ""; updatingTo = state.UpdatingTo ?? "";
    }

    private void StoreUpdateOptions(LibraryState state)
    {
        state.IncludePrereleases = includePrereleases;
        state.UpdateChannelVersion = CurrentUpdateChannelVersion;
        state.CheckUpdatesAutomatically = checkUpdatesAutomatically;
        state.LastUpdateCheckUtc = lastUpdateCheckUtc;
        state.UpdatingFrom = updatingFrom; state.UpdatingTo = updatingTo;
    }

    /// <summary>True when the quiet daily check is due.</summary>
    public static bool AutomaticCheckDue(bool enabled, DateTime? lastUtc, DateTime nowUtc) =>
        enabled && (lastUtc is not { } last || last > nowUtc || nowUtc - last >= AutomaticCheckInterval);

    /// <summary>The wait after <paramref name="failures"/> quiet checks failed in a row: 1, 2, 4, 8 and 16 hours, then the daily interval.</summary>
    public static TimeSpan AutomaticRetryDelay(int failures) =>
        failures <= 0 ? TimeSpan.Zero : TimeSpan.FromHours(Math.Min(AutomaticCheckInterval.TotalHours, Math.Pow(2, Math.Min(failures, 10) - 1)));

    /// <summary>True when no retry wait is pending after failed quiet checks (a clock change never blocks a retry).</summary>
    public static bool AutomaticRetryDue(int failures, DateTime? lastFailureUtc, DateTime nowUtc) =>
        failures <= 0 || lastFailureUtc is not { } failed || failed > nowUtc || nowUtc - failed >= AutomaticRetryDelay(failures);

    private void InitializeEasyUpdates()
    {
        updatingSettingsControls = true;
        IncludePrereleasesCheck.IsChecked = includePrereleases;
        CheckUpdatesAutomaticallyCheck.IsChecked = checkUpdatesAutomatically;
        updatingSettingsControls = false;
        UpdateStatusText.Text = "No update check yet this session.";
        IncludePrereleasesCheck.IsCheckedChanged += (_, _) =>
        {
            if (updatingSettingsControls || !_isReady) return;
            includePrereleases = IncludePrereleasesCheck.IsChecked == true; SaveLibrary(); RefreshReleaseDetails();
        };
        CheckUpdatesAutomaticallyCheck.IsCheckedChanged += (_, _) =>
        {
            if (updatingSettingsControls || !_isReady) return;
            checkUpdatesAutomatically = CheckUpdatesAutomaticallyCheck.IsChecked == true; SaveLibrary();
        };
        if (_backgroundWork && !IsInstalledCopy) PortableUpdater.CleanUp(AppFolder);
        ReportFinishedUpdate();
        if (channelMovedToStable)
        {
            // Said once: the move is saved now, so the next start doesn't repeat it.
            UpdateChannelNotice.IsVisible = UpdateChannelMovedText.IsVisible = true;
            SaveLibrary();
        }
        if (_backgroundWork) { var data = _library.DataDirectory; _ = Task.Run(() => DeleteDownloadedUpdates(data)); }
        if (_backgroundWork)
        {
            // Shortly after startup (also when LootDrop starts in the tray), then hourly while it runs, so a copy that stays in the
            // tray for weeks still checks about once a day and a check that failed (offline at sign-in) is retried with backoff.
            DispatcherTimer.RunOnce(() => _ = CheckForUpdatesQuietlyAsync(), TimeSpan.FromSeconds(20));
            _updateCheckTimer.Tick += (_, _) => _ = CheckForUpdatesQuietlyAsync();
            _updateCheckTimer.Start();
            Closed += (_, _) => _updateCheckTimer.Stop();
        }
        RefreshInstallAvailability();
        RefreshReleaseDetails();
    }

    /// <summary>After an update restarts LootDrop: say what happened, then forget it.</summary>
    private void ReportFinishedUpdate()
    {
        if (updatingTo.Length == 0) return;
        var message = updatingTo == UpdateService.CurrentVersionText
            ? $"Updated from {updatingFrom} to {updatingTo}. Your collection and settings were kept."
            : $"The update to {updatingTo} didn't finish, so LootDrop {UpdateService.CurrentVersionText} is still in use. Try Install update again.";
        StatusText.Text = message; UpdateStatusText.Text = message;
        updatingFrom = updatingTo = "";
        SaveLibrary();
    }

    /// <summary>
    /// Deletes the installers and ZIPs earlier updates downloaded into Updates\&lt;id&gt;; they're only needed until the update runs.
    /// Runs at startup, when no update is in progress. A setup that is still running keeps its file, which goes next time.
    /// </summary>
    public static void DeleteDownloadedUpdates(string dataDirectory)
    {
        var root = Path.Combine(dataDirectory, "Updates");
        try
        {
            if (!Directory.Exists(root) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    // A link is removed without following it, so nothing outside the data folder is touched.
                    if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(folder);
                    else Directory.Delete(folder, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task CheckForUpdatesQuietlyAsync()
    {
        var now = DateTime.UtcNow;
        if (!_backgroundWork || _updateWork != null || !AutomaticCheckDue(checkUpdatesAutomatically, lastUpdateCheckUtc, now) ||
            !AutomaticRetryDue(quietCheckFailures, lastQuietFailureUtc, now)) return;
        await CheckForUpdatesAsync();
        if (lastCheckSucceeded) return;
        quietCheckFailures++; lastQuietFailureUtc = DateTime.UtcNow;
    }

    /// <summary>Called after every check: records it and shows the Update button and announcements.</summary>
    private void UpdateCheckFinished(bool succeeded)
    {
        lastCheckSucceeded = succeeded;
        if (succeeded) { lastUpdateCheckUtc = DateTime.UtcNow; quietCheckFailures = 0; lastQuietFailureUtc = null; if (_isReady) SaveLibrary(); }
        var newer = _availableUpdate != null && UpdateService.IsNewer(_availableUpdate, UpdateService.CurrentVersion) ? _availableUpdate : null;
        NavUpdateButton.IsVisible = newer != null;
        if (newer != null)
        {
            SetUpdateButtonText();
            ToolTip.SetTip(NavUpdateButton, $"LootDrop {newer.Tag} is available. Open App updates to see your options.");
        }
        RefreshReleaseDetails();
        (Application.Current as App)?.SetUpdateMenu(InstallUpdateButton.IsEnabled ? newer?.Tag : null);
        if (newer == null || _notifiedUpdateTag == newer.Tag) return;
        _notifiedUpdateTag = newer.Tag;
        LastUpdateNotice = $"LootDrop {newer.Tag} is available";
        if (IsVisible && WindowState != WindowState.Minimized) { StatusText.Text = LastUpdateNotice + ". Open App updates to see your options."; return; }
        if (!_backgroundWork || !QuietTime.IsGoodMoment()) return;
        try
        {
            _notification?.Close();
            _notification = new NotificationWindow(LastUpdateNotice, "Open Updates to review this release and see what this copy can install or download.",
                "Click to open Updates", Resources, FontFamily, Icon, () => { RestoreFromTray(); OpenUpdates(); });
            _notification.Closed += (_, _) => _notification = null;
            _notification.Show();
        }
        catch (Exception) { }
    }

    private void ChannelNoticeOpenUpdates_Click(object? sender, RoutedEventArgs e)
    {
        UpdateChannelNotice.IsVisible = false;
        OpenUpdates();
    }

    private void ChannelNoticeDismiss_Click(object? sender, RoutedEventArgs e) => UpdateChannelNotice.IsVisible = false;

    private void SetUpdateButtonText()
    {
        var tag = _availableUpdate?.Tag ?? "";
        NavUpdateButton.Content = sidebarCollapsed || navigationWidth < 200 ? "⬆" : "⬆ Update to " + tag;
    }

    private void OpenUpdates()
    {
        if (currentSection != "settings") NavigateTo("settings");
        SelectSettingsCategory("updates");
    }

    private void FooterUpdate_Click(object? sender, RoutedEventArgs e)
    {
        OpenUpdates();
        if (InstallUpdateButton.IsEnabled) InstallUpdate_Click(InstallUpdateButton, e);
    }

    /// <summary>Tray: install the found update straight away, otherwise check.</summary>
    public async Task UpdateFromTrayAsync()
    {
        RestoreFromTray();
        OpenUpdates();
        if (InstallUpdateButton.IsEnabled) { InstallUpdate_Click(InstallUpdateButton, new RoutedEventArgs()); return; }
        await CheckForUpdatesAsync();
    }

    // ---------- Install ----------

    private void RefreshInstallAvailability()
    {
        var release = _availableUpdate;
        var newer = release != null && UpdateService.IsNewer(release, UpdateService.CurrentVersion);
        var installed = IsInstalledCopy;
        DownloadUpdateButton.Content = release is { ManualMigration: true } ? "Download update" : "Download package instead.";
        if (release is { ManualMigration: true })
        {
            InstallUpdateButton.IsEnabled = false;
            var manual = UpdateService.ManualMigrationPackage(release, installed);
            DownloadUpdateButton.IsEnabled = newer && manual != null && _updateWork == null;
            InstallUpdateNote.Text = manual == null ? "No verified package for this copy is ready yet." :
                installed ? "Download the official Setup in your browser. Close LootDrop, then run Setup over your existing copy." :
                "Download the official portable ZIP in your browser. Close LootDrop and keep your LootDrop-Data folder when updating.";
            return;
        }
        var asset = InstallablePackage(installed, out var portableReason);
        InstallUpdateButton.IsEnabled = asset != null && _updateWork == null;
        DownloadUpdateButton.IsEnabled = newer && release is { Signed: true } && release.Assets.Count > 0 && _updateWork == null;
        InstallUpdateNote.Text = !newer
            ? (release == null ? "Check for app updates to see available packages." : "No newer release is available on this channel.")
            : release is { Signed: false }
                ? $"In-app download and install are unavailable for {release.Tag}: the signed checksums are missing. See Release notes."
                : asset == null
                    ? portableReason != null
                        ? $"This portable or unpacked copy can’t update itself here ({portableReason}). Use Download package if available."
                        : "There is no compatible package for one-step installation of this copy. Use Download package if available."
                    : installed
                        ? "Install update verifies the installer, closes LootDrop, installs and reopens it. Your collection and settings stay in place."
                        : "Install update verifies the portable ZIP, replaces LootDrop.exe and restarts. LootDrop-Data stays in place; the previous executable is kept.";
    }

    internal Func<string, string?, string?> PortableUpdateProbe { get; set; } = PortableUpdater.WhyNot;

    private UpdateAsset? InstallablePackage(bool installed, out string? portableReason)
    {
        portableReason = null;
        if (_availableUpdate == null || _availableUpdate.ManualMigration || _updateService.IsMigrationBuild || !_availableUpdate.Signed || !UpdateService.IsNewer(_availableUpdate, UpdateService.CurrentVersion)) return null;
        var suffix = installed ? "-Setup.exe" : "-Portable-win-x64.zip";
        var package = _availableUpdate.Assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.Ordinal));
        if (!installed && package != null) portableReason = PortableUpdateProbe(AppFolder, AppExePath);
        return portableReason == null ? package : null;
    }
    /// <summary>Fixed LootDrop Setup switches: install over this copy without questions once LootDrop has closed, then reopen it.</summary>
    public static IReadOnlyList<string> InstallerArguments => SetupOptions.UpdateArguments;

    /// <summary>Lets the checks confirm without a dialog; null shows the real one.</summary>
    internal Func<UpdateRelease, UpdateAsset, Task<bool>>? ConfirmInstallOverride { get; set; }
    /// <summary>Lets the checks see the restart instead of starting a program and closing.</summary>
    internal Action<ProcessStartInfo>? StartAndExitOverride { get; set; }

    private async void InstallUpdate_Click(object? sender, RoutedEventArgs e) => await InstallUpdateAsync();

    internal async Task InstallUpdateAsync()
    {
        var release = _availableUpdate; var asset = InstallablePackage(IsInstalledCopy, out _);
        if (_updateWork != null || release == null || asset == null) return;
        if (!await (ConfirmInstallOverride ?? ConfirmInstallAsync)(release, asset)) return;
        var portable = asset.Name.EndsWith("-Portable-win-x64.zip", StringComparison.Ordinal);
        _updateWork = new CancellationTokenSource();
        CheckUpdatesButton.IsEnabled = IncludePrereleasesCheck.IsEnabled = DownloadUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = NavUpdateButton.IsEnabled = false;
        CancelUpdateButton.IsEnabled = true;
        var folder = Path.Combine(_library.DataDirectory, "Updates", Guid.NewGuid().ToString("N"));
        var replaced = false;
        try
        {
            Directory.CreateDirectory(folder);
            var progress = new Progress<int>(p => { if (_updateWork != null) UpdateStatusText.Text = $"Downloading {release.Tag}: {p}% · its SHA-256 is checked before anything is installed."; });
            var path = await _updateService.DownloadAsync(release, asset, folder, _updateWork.Token, progress);
            _updateWork.Token.ThrowIfCancellationRequested();
            ProcessStartInfo start;
            if (portable)
            {
                UpdateStatusText.Text = "Signature and SHA-256 verified. Replacing LootDrop.exe…";
                await Task.Run(() => PortableUpdater.Apply(path, AppFolder, release.Version, PortableVersionReader));
                replaced = true;
                start = new ProcessStartInfo(Path.Combine(AppFolder, PortableUpdater.ExeName)) { UseShellExecute = false, WorkingDirectory = AppFolder };
                start.ArgumentList.Add("--after-update"); start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (!IsVisible) start.ArgumentList.Add("--tray");
            }
            else
            {
                UpdateStatusText.Text = "Signature and SHA-256 verified. Starting the installer; LootDrop will close and reopen.";
                start = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = folder };
                foreach (var argument in InstallerArguments) start.ArgumentList.Add(argument);
                // Name this copy's folder, so a copy whose Installed apps entry is gone is updated in place instead of Setup
                // installing a second copy into its default folder.
                start.ArgumentList.Add("--dir"); start.ArgumentList.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppFolder)));
            }
            updatingFrom = UpdateService.CurrentVersionText; updatingTo = release.Version.ToString(3);
            CaptureWindowPlacement(); SaveLibrary();
            StartAndExit(start);
        }
        catch (Exception ex)
        {
            // A replaced program that could not be started is put back so this copy keeps working.
            if (replaced) { try { PortableUpdater.RestorePrevious(AppFolder); } catch (Exception) { } }
            if (updatingTo.Length > 0) { updatingFrom = updatingTo = ""; SaveLibrary(); }
            UpdateStatusText.Text = ex is OperationCanceledException ? "Update cancelled. Nothing was installed."
                : ex is InvalidDataException ? "The update was not installed: " + ex.Message
                : "The update could not be installed. Nothing was changed; try again, or use Download package and install it yourself.";
            try { Directory.Delete(folder, true); } catch (Exception) { }
        }
        finally
        {
            _updateWork?.Dispose(); _updateWork = null;
            CheckUpdatesButton.IsEnabled = IncludePrereleasesCheck.IsEnabled = NavUpdateButton.IsEnabled = true; CancelUpdateButton.IsEnabled = false;
            DownloadUpdateButton.IsEnabled = _availableUpdate?.Assets.Count > 0;
            RefreshInstallAvailability();
        }
    }

    private void StartAndExit(ProcessStartInfo start)
    {
        if (StartAndExitOverride != null) { StartAndExitOverride(start); return; }
        Process.Start(start)?.Dispose();
        AllowExit();
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }

    private async Task<bool> ConfirmInstallAsync(UpdateRelease release, UpdateAsset asset)
    {
        var portable = asset.Name.EndsWith("-Portable-win-x64.zip", StringComparison.Ordinal);
        var dialog = new Window { Title = "Install LootDrop " + release.Tag + "?", Width = 500, SizeToContent = SizeToContent.Height, CanResize = false,
            CanMinimize = false, CanMaximize = false, ShowInTaskbar = false, Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant,
            Background = Resources["AppBackgroundBrush"] as IBrush, Foreground = Resources["PrimaryTextBrush"] as IBrush, FontFamily = FontFamily };
        var install = new Button { Content = "Install and restart", IsDefault = true };
        var cancel = new Button { Content = "Not now", IsCancel = true };
        install.Click += (_, _) => dialog.Close(true); cancel.Click += (_, _) => dialog.Close(false);
        var what = portable
            ? "checks its signature and SHA-256, replaces LootDrop.exe in this folder (keeping the old one as LootDrop.exe.previous) and restarts"
            : "checks its signature and SHA-256, then closes, installs it and reopens";
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
        {
            new TextBlock { Text = $"Install LootDrop {release.Tag}{(release.Prerelease ? " (tester prerelease)" : "")}?", FontWeight = FontWeight.Bold, FontSize = 16 },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"You have {UpdateService.CurrentVersionText}. LootDrop downloads {asset.Name} ({asset.Size / 1048576.0:0.#} MB) from GitHub, {what}. Your collection and settings are kept. LootDrop has signed checksums but no Authenticode certificate, so Windows SmartScreen may ask you to confirm." },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { cancel, install } }
        }};
        return await dialog.ShowDialog<bool>(this);
    }
}
