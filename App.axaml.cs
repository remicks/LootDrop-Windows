using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using System.IO;
using Avalonia.Controls.ApplicationLifetimes;
using System;
using Avalonia.Markup.Xaml;
using LootDrop.Services;
using LootDrop.ViewModels;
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

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _window = new MainWindow { DataContext = new MainViewModel() };
            desktop.MainWindow = _window;
            _window.ApplySavedIcon();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void TrayShow_Click(object? sender, EventArgs e) => _window?.RestoreFromTray();
    private void TraySettings_Click(object? sender, EventArgs e) => _window?.OpenSettingsFromTray();
    private async void TrayCheckUpdates_Click(object? sender, EventArgs e)
    {
        if (_window != null) await _window.CheckForUpdatesFromTrayAsync();
    }
    private async void TrayExit_Click(object? sender, EventArgs e)
    {
        if (_window != null) { await _window.RequestExitAsync(); return; }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
