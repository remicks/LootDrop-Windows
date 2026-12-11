using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace LootDrop.Views;

/// <summary>
/// A small themed popup in the corner of the main display announcing new offers. It never takes focus,
/// has no taskbar entry and closes itself; clicking it opens Discover.
/// </summary>
public sealed class NotificationWindow : Window
{
    public const int MaxTitles = 3;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };

    public static string Headline(int count) => count == 1 ? "1 new free game" : $"{count} new free games";

    public static string Body(IReadOnlyList<string> titles, int count)
    {
        var shown = titles.Where(t => !string.IsNullOrWhiteSpace(t)).Take(MaxTitles)
            .Select(t => t.Length > 60 ? t[..57] + "..." : t).ToList();
        var more = count - shown.Count;
        return string.Join("\n", shown) + (more > 0 ? $"\n+{more} more" : "");
    }

    public NotificationWindow(int count, IReadOnlyList<string> titles, IResourceDictionary theme, FontFamily font, WindowIcon? icon, Action open)
        : this(Headline(count), Body(titles, count), "Click to open Discover", theme, font, icon, open) { }

    /// <summary>Any short announcement, such as an available update.</summary>
    public NotificationWindow(string headline, string body, string hint, IResourceDictionary theme, FontFamily font, WindowIcon? icon, Action open)
    {
        Title = "LootDrop: " + headline;
        Width = 340; SizeToContent = SizeToContent.Height;
        CanResize = false; CanMinimize = false; CanMaximize = false;
        WindowDecorations = WindowDecorations.None; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Icon = icon; FontFamily = font;
        Background = theme["PanelBrush"] as IBrush;
        var accent = theme["AccentBrush"] as IBrush;
        var close = new Button { Content = "✕", Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
        ToolTip.SetTip(close, "Dismiss");
        AutomationProperties.SetName(close, "Dismiss notification");
        close.Click += (_, e) => { e.Handled = true; Close(); };
        Content = new Border
        {
            BorderBrush = accent, BorderThickness = new Thickness(0, 0, 0, 3), Padding = new Thickness(16, 12),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children =
                {
                    new StackPanel { Spacing = 4, Children =
                    {
                        new TextBlock { Text = "LOOTDROP", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = theme["TextAccentBrush"] as IBrush },
                        new TextBlock { Text = headline, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = theme["PrimaryTextBrush"] as IBrush },
                        new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Foreground = theme["PrimaryTextBrush"] as IBrush },
                        new TextBlock { Text = hint, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), Foreground = theme["MutedTextBrush"] as IBrush }
                    }},
                    close
                }
            }
        };
        Grid.SetColumn(close, 1);
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { Close(); open(); } };
        _timer.Tick += (_, _) => Close();
        Opened += (_, _) => { PlaceInCorner(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    private void PlaceInCorner()
    {
        try
        {
            if (Screens.Primary is not { } screen) return;
            var area = screen.WorkingArea; var scale = screen.Scaling > 0 ? screen.Scaling : 1;
            var size = PixelSize.FromSize(Bounds.Size, scale);
            var margin = (int)(16 * scale);
            Position = new PixelPoint(area.Right - size.Width - margin, area.Bottom - size.Height - margin);
        }
        catch (Exception) { } // Placement is cosmetic; the popup still closes itself.
    }
}
