using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using System.IO;
using Avalonia.Controls.ApplicationLifetimes;
using System;
using System.Linq;
using Avalonia.Markup.Xaml;
using LootDrop.Services;
using LootDrop.Views;
using SkiaSharp;

namespace LootDrop;

public partial class App : Application
{
    private MainWindow? _window;
    private string _trayIconKey = "purple";
    private WindowIcon? _plainTrayIcon;
    private TrayLook _trayLook = TrayLook.Ready;
    private string _trayTip = TrayStatus.Tip(false, 0, Array.Empty<string>());

    public void SetThemeIcon(string themeKey, Window? window = null)
    {
        var normalized = themeKey.ToLowerInvariant();
        if (normalized is not ("purple" or "blue" or "cyan" or "green" or "red" or "orange" or "pink" or "gold"))
            normalized = "purple";
        try
        {
            var iconUri = new Uri($"avares://LootDrop/Assets/lootdrop-{normalized}.ico");
            using var stream = AssetLoader.Open(iconUri);
            var icon = new WindowIcon(stream);
            if (window != null) window.Icon = icon; else if (_window != null) _window.Icon = icon;
            _trayIconKey = normalized;
            _plainTrayIcon = icon; // Without a status badge the tray shares the window's icon.
            UpdateTrayIcon();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Could not load theme icon: {ex}"); }
    }

    /// <summary>Shows refresh/feed/new-offer state on the tray icon (RMPCS-style status tray icon).</summary>
    public void SetTrayStatus(TrayLook look, string tip)
    {
        if (look == _trayLook && tip == _trayTip) return;
        var iconChanged = look != _trayLook;
        _trayLook = look; _trayTip = tip;
        if (iconChanged) UpdateTrayIcon();
        else foreach (var tray in TrayIcon.GetIcons(this) ?? new TrayIcons()) tray.ToolTipText = _trayTip;
    }

    private void UpdateTrayIcon()
    {
        var trayIcons = TrayIcon.GetIcons(this);
        if (trayIcons == null) return;
        var badge = TrayStatus.BadgeHex(_trayLook);
        var icon = badge == null ? _plainTrayIcon ?? BadgedIcon(_trayIconKey, null) : BadgedIcon(_trayIconKey, badge);
        foreach (var tray in trayIcons) { if (icon != null) tray.Icon = icon; tray.ToolTipText = _trayTip; }
    }

    // Draws a small status dot on the themed icon. Any drawing problem falls back to the plain icon.
    private static WindowIcon? BadgedIcon(string key, string? badgeHex)
    {
        try
        {
            using var source = AssetLoader.Open(new Uri($"avares://LootDrop/Assets/lootdrop-{key}.ico"));
            if (badgeHex == null) return new WindowIcon(source);
            using var original = SKBitmap.Decode(source);
            if (original == null) return null;
            const int size = 64;
            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            using (var scaled = original.Resize(new SKImageInfo(size, size), new SKSamplingOptions(SKCubicResampler.Mitchell)))
                canvas.DrawBitmap(scaled ?? original, new SKRect(0, 0, size, size));
            using var outline = new SKPaint { Color = new SKColor(16, 14, 24), IsAntialias = true };
            using var fill = new SKPaint { Color = SKColor.Parse(badgeHex), IsAntialias = true };
            canvas.DrawCircle(size - 15, size - 15, 15, outline);
            canvas.DrawCircle(size - 15, size - 15, 11, fill);
            using var image = surface.Snapshot();
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            return new WindowIcon(new MemoryStream(png.ToArray()));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Tray status icon unavailable: {ex.Message}"); return null; }
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>Set by Program when this process owns the data folder; a second launch asks it to show.</summary>
    public static SingleInstance? Instance { get; set; }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Unexpected UI errors are reported and LootDrop keeps running (RMPCS problem reports).
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                ProblemReporter.Record("Unexpected error", e.Exception);
                e.Handled = true;
            };
            ProblemReporter.StartWatchdog(action => Avalonia.Threading.Dispatcher.UIThread.Post(action), TimeSpan.FromSeconds(3));
            if (PortableMigration.ShouldOffer(AppPaths.IsPortable, AppPaths.DataRoot, AppPaths.LocalDataRoot))
                OfferPortableCopy(desktop);
            else CreateMainWindow(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void CreateMainWindow(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _window = new MainWindow();
        desktop.MainWindow = _window;
        _window.ApplySavedIcon();
        Instance?.ListenForShowRequests(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => _window?.RestoreFromTray()));
    }

    // Runs before the main window loads its library, so the copied collection is what it reads.
    private void OfferPortableCopy(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var previousMode = desktop.ShutdownMode;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var prompt = new Window { Title = "LootDrop portable copy", Width = 480, Height = 240, CanResize = false, CanMinimize = false, CanMaximize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark };
        var copy = new Button { Content = "Copy my collection", IsDefault = true };
        var fresh = new Button { Content = "Start empty", IsCancel = true };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var started = false;
        void Continue()
        {
            if (started) return; started = true;
            prompt.Close();
            CreateMainWindow(desktop);
            _window!.Show();
            desktop.ShutdownMode = previousMode;
        }
        copy.Click += (_, _) =>
        {
            try { PortableMigration.Copy(AppPaths.LocalDataRoot, AppPaths.DataRoot); Continue(); }
            catch (Exception ex) { status.Text = "The collection could not be copied: " + ex.Message + " Choose Start empty to continue."; copy.IsEnabled = false; }
        };
        fresh.Click += (_, _) => Continue();
        prompt.Closed += (_, _) => { if (!started) { started = true; CreateMainWindow(desktop); _window!.Show(); desktop.ShutdownMode = previousMode; } };
        prompt.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
        {
            new TextBlock { Text = "This is a portable copy of LootDrop", FontWeight = Avalonia.Media.FontWeight.Bold, FontSize = 16 },
            new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = "It keeps its data in the LootDrop-Data folder next to LootDrop.exe, so it can run from a USB stick. Copy your collection, themes, backups and settings from this PC into it? The original stays where it is." },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { fresh, copy } },
            status
        }};
        prompt.Show();
    }

    private void TrayToggle_Click(object? sender, EventArgs e) => _window?.ToggleFromTray();
    private void TrayPause_Click(object? sender, EventArgs e) => _window?.ToggleAutoRefreshPause();

    /// <summary>Keeps the tray menu's pause item in step with the setting.</summary>
    public void SetPauseMenu(bool paused)
    {
        foreach (var tray in TrayIcon.GetIcons(this) ?? new TrayIcons())
            foreach (var item in tray.Menu?.Items.OfType<NativeMenuItem>() ?? Enumerable.Empty<NativeMenuItem>())
                if (item.Header is "Pause auto-refresh" or "Resume auto-refresh") item.Header = paused ? "Resume auto-refresh" : "Pause auto-refresh";
    }

    /// <summary>The tray's update item reads "Install update (vX)…" while one is available (0.8.3).</summary>
    public void SetUpdateMenu(string? tag)
    {
        foreach (var tray in TrayIcon.GetIcons(this) ?? new TrayIcons())
            foreach (var item in tray.Menu?.Items.OfType<NativeMenuItem>() ?? Enumerable.Empty<NativeMenuItem>())
                if (item.Header is string h && (h == "Check for app updates" || h.StartsWith("Install update", StringComparison.Ordinal)))
                    item.Header = tag == null ? "Check for app updates" : $"Install update ({tag})…";
    }

    private void TrayShow_Click(object? sender, EventArgs e) => _window?.RestoreFromTray();
    private void TrayHide_Click(object? sender, EventArgs e) => _window?.HideFromTray();
    private void TraySettings_Click(object? sender, EventArgs e) => _window?.OpenSettingsFromTray();
    private async void TrayCheckUpdates_Click(object? sender, EventArgs e)
    {
        if (_window != null) await _window.UpdateFromTrayAsync();
    }
    private async void TrayExit_Click(object? sender, EventArgs e)
    {
        if (_window != null) { await _window.RequestExitAsync(); return; }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
