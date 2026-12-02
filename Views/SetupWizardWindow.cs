using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using LootDrop.Services;

namespace LootDrop.Views;

public sealed record SetupChoices(string Theme, string FontKey, IReadOnlyList<string> Platforms, IReadOnlyList<string> Stores,
    bool MinimizeToTray, bool CloseToTray, bool StartWithWindows, bool NotifyNewOffers, int RefreshMinutes);

/// <summary>
/// First-run setup (ported from RMPCS/RustyLlama): look, what you play, and tray/alerts. Nothing is applied
/// until Finish; Later closes it and asks again next launch. It can be reopened from Settings > General.
/// </summary>
public sealed class SetupWizardWindow : Window
{
    public static readonly string[] PlatformNames = { "PC", "Android", "PlayStation", "Xbox", "iOS" };
    public static readonly string[] StoreNames = { "Epic Games", "Steam", "DRM-Free", "GOG", "Itch.io", "Ubisoft", "CheapShark" };
    public static readonly int[] RefreshChoices = { 10, 20, 30, 60 };

    public ComboBox ThemeBox { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    public ComboBox FontBox { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    public IReadOnlyList<CheckBox> PlatformChecks { get; }
    public IReadOnlyList<CheckBox> StoreChecks { get; }
    public CheckBox MinimizeCheck { get; } = new() { Content = "Minimize to the system tray" };
    public CheckBox CloseCheck { get; } = new() { Content = "Close button sends LootDrop to the tray" };
    public CheckBox StartupCheck { get; } = new() { Content = "Start LootDrop with Windows, in the tray" };
    public CheckBox NotifyCheck { get; } = new() { Content = "Show a notification when new free games arrive while LootDrop is in the tray" };
    public ComboBox RefreshBox { get; } = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 220 };
    public Button BackButton { get; } = new() { Content = "Back" };
    public Button NextButton { get; } = new() { Content = "Next" };
    public Button LaterButton { get; } = new() { Content = "Later" };
    public int Page { get; private set; }
    public const int PageCount = 3;

    private readonly Control[] _pages;
    private readonly TextBlock _step = new() { FontSize = 11 };

    public SetupWizardWindow(SetupChoices current, IResourceDictionary theme, FontFamily font, WindowIcon? icon)
    {
        Title = "Set up LootDrop"; Width = 560; Height = 520; CanResize = false; CanMinimize = false; CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Icon = icon; FontFamily = font;
        Background = theme["AppBackgroundBrush"] as IBrush; Foreground = theme["PrimaryTextBrush"] as IBrush;
        var muted = theme["MutedTextBrush"] as IBrush; var accent = theme["TextAccentBrush"] as IBrush;
        TextBlock Heading(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeight.Bold };
        TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = muted };

        ThemeBox.ItemsSource = ThemeCatalog.Presets.Keys.ToArray();
        ThemeBox.SelectedItem = ThemeCatalog.Presets.ContainsKey(current.Theme) ? current.Theme : "Purple";
        FontBox.ItemsSource = FontCatalog.Choices.Select(c => c.Name).ToArray();
        FontBox.SelectedIndex = Math.Max(0, FontCatalog.Choices.ToList().FindIndex(c => c.Key == current.FontKey));
        PlatformChecks = PlatformNames.Select(p => new CheckBox { Content = p, Tag = p, IsChecked = current.Platforms.Contains(p) }).ToArray();
        StoreChecks = StoreNames.Select(s => new CheckBox { Content = s, Tag = s, IsChecked = current.Stores.Contains(s) }).ToArray();
        MinimizeCheck.IsChecked = current.MinimizeToTray; CloseCheck.IsChecked = current.CloseToTray;
        StartupCheck.IsChecked = current.StartWithWindows; NotifyCheck.IsChecked = current.NotifyNewOffers;
        RefreshBox.ItemsSource = RefreshChoices.Select(m => m == 60 ? "Every hour" : $"Every {m} minutes").ToArray();
        RefreshBox.SelectedIndex = Math.Max(0, Array.IndexOf(RefreshChoices, current.RefreshMinutes));

        _pages = new Control[]
        {
            new StackPanel { Spacing = 12, Children = { Heading("Welcome to LootDrop"),
                Note("LootDrop finds free game giveaways and keeps your wishlist and claimed games on this PC. Pick a look to start; you can change everything later in Settings and Themes."),
                new TextBlock { Text = "Theme" }, ThemeBox, new TextBlock { Text = "Font" }, FontBox } },
            new StackPanel { Spacing = 10, Children = { Heading("What do you play?"),
                Note("Choose platforms and stores to show by default. Leave everything unticked to see all offers. Your choice is remembered on launch."),
                new TextBlock { Text = "Platforms", Foreground = accent }, new WrapPanel { Children = { } },
                new TextBlock { Text = "Stores", Foreground = accent }, new WrapPanel { Children = { } } } },
            new StackPanel { Spacing = 10, Children = { Heading("Tray and alerts"),
                Note("LootDrop can keep checking for offers from the system tray."),
                MinimizeCheck, CloseCheck, StartupCheck, NotifyCheck, new TextBlock { Text = "Check for new offers" }, RefreshBox } }
        };
        var platforms = (WrapPanel)((StackPanel)_pages[1]).Children[3];
        var stores = (WrapPanel)((StackPanel)_pages[1]).Children[5];
        foreach (var c in PlatformChecks) { c.Margin = new Thickness(0, 0, 14, 4); platforms.Children.Add(c); }
        foreach (var c in StoreChecks) { c.Margin = new Thickness(0, 0, 14, 4); stores.Children.Add(c); }

        var host = new ContentControl();
        BackButton.Click += (_, _) => Show(Page - 1, host);
        NextButton.Click += (_, _) => { if (Page < PageCount - 1) Show(Page + 1, host); else Close(Collect()); };
        LaterButton.Click += (_, _) => Close(null);
        ToolTip.SetTip(LaterButton, "Nothing is saved. LootDrop asks again next time it opens.");
        _step.Foreground = muted;
        Content = new DockPanel
        {
            Margin = new Thickness(24),
            Children =
            {
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(0, 16, 0, 0),
                    Children = { _step, LaterButton, BackButton, NextButton } },
                host
            }
        };
        DockPanel.SetDock((Control)((DockPanel)Content).Children[0], Dock.Bottom);
        Grid.SetColumn(LaterButton, 1); Grid.SetColumn(BackButton, 2); Grid.SetColumn(NextButton, 3);
        LaterButton.Margin = BackButton.Margin = new Thickness(8, 0, 0, 0); NextButton.Margin = new Thickness(8, 0, 0, 0);
        _step.VerticalAlignment = VerticalAlignment.Center;
        Show(0, host);
    }

    private void Show(int page, ContentControl host)
    {
        Page = Math.Clamp(page, 0, PageCount - 1);
        host.Content = _pages[Page];
        BackButton.IsEnabled = Page > 0;
        NextButton.Content = Page == PageCount - 1 ? "Finish" : "Next";
        _step.Text = $"Step {Page + 1} of {PageCount}";
    }

    public void GoTo(int page) => Show(page, (ContentControl)((DockPanel)Content!).Children[1]);

    public SetupChoices Collect() => new(
        ThemeBox.SelectedItem as string ?? "Purple",
        FontCatalog.Choices[Math.Clamp(FontBox.SelectedIndex, 0, FontCatalog.Choices.Count - 1)].Key,
        PlatformChecks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToArray(),
        StoreChecks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToArray(),
        MinimizeCheck.IsChecked == true, CloseCheck.IsChecked == true, StartupCheck.IsChecked == true,
        NotifyCheck.IsChecked == true, RefreshChoices[Math.Clamp(RefreshBox.SelectedIndex, 0, RefreshChoices.Length - 1)]);
}
