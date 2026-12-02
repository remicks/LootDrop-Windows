using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace LootDrop.Services;

/// <summary>Bounds for the resizable navigation pane (ported from RMPCS 0.14.13).</summary>
public static class NavigationLayout
{
    public const double DefaultWidth = 220, MinimumWidth = 160, MaximumWidth = 360, CompactWidth = 76, DividerWidth = 6;

    /// <summary>Anything unreadable (NaN, infinity, out of range) falls back or clamps to a usable width.</summary>
    public static double Width(double value) =>
        double.IsFinite(value) ? Math.Round(Math.Clamp(value, MinimumWidth, MaximumWidth)) : DefaultWidth;
}

/// <summary>
/// Restores a remembered window onto a display that still exists (ported from RMPCS 0.14.6/0.14.11).
/// All values are physical pixels.
/// </summary>
public static class WindowPlacement
{
    /// <summary>At least this much of the window must overlap a work area to keep the saved spot.</summary>
    public const int MinimumVisible = 120;

    /// <summary>
    /// Returns the saved rectangle moved and shrunk to fit the work area it overlaps most,
    /// or null when it no longer overlaps any work area enough (the caller then centers the window).
    /// </summary>
    public static PixelRect? Fit(PixelRect saved, IReadOnlyList<PixelRect> workAreas, PixelSize minimum)
    {
        if (saved.Width <= 0 || saved.Height <= 0 || workAreas.Count == 0) return null;
        var best = workAreas
            .Select(area => (area, overlap: Overlap(saved, area)))
            .OrderByDescending(x => x.overlap.Width * (long)x.overlap.Height)
            .First();
        if (best.overlap.Width < Math.Min(MinimumVisible, saved.Width) || best.overlap.Height < Math.Min(MinimumVisible, saved.Height))
            return null;
        var area = best.area;
        var width = Math.Min(Math.Max(saved.Width, Math.Min(minimum.Width, area.Width)), area.Width);
        var height = Math.Min(Math.Max(saved.Height, Math.Min(minimum.Height, area.Height)), area.Height);
        var x = Math.Clamp(saved.X, area.X, area.Right - width);
        var y = Math.Clamp(saved.Y, area.Y, area.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>
    /// The first-launch window: the desired size shrunk to fit the work area (minus a small margin, but never
    /// below the minimum or above the area itself) and centered on it.
    /// </summary>
    public static PixelRect FitDefault(PixelSize desired, PixelRect workArea, PixelSize minimum, int margin)
    {
        var width = Math.Min(Math.Max(Math.Min(desired.Width, workArea.Width - 2 * margin), minimum.Width), workArea.Width);
        var height = Math.Min(Math.Max(Math.Min(desired.Height, workArea.Height - 2 * margin), minimum.Height), workArea.Height);
        return new PixelRect(workArea.X + (workArea.Width - width) / 2, workArea.Y + (workArea.Height - height) / 2, width, height);
    }

    /// <summary>True when enough of the window is on some work area that it can still be grabbed.</summary>
    public static bool IsReachable(PixelRect window, IReadOnlyList<PixelRect> workAreas) =>
        workAreas.Any(area =>
        {
            var overlap = Overlap(window, area);
            return overlap.Width >= Math.Min(MinimumVisible, window.Width) && overlap.Height >= Math.Min(48, window.Height);
        });

    private static PixelSize Overlap(PixelRect a, PixelRect b)
    {
        var width = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        return width <= 0 || height <= 0 ? new PixelSize(0, 0) : new PixelSize(width, height);
    }
}

/// <summary>What the tray icon shows (adapted from RMPCS 0.14.11's idle/busy/attention icon).</summary>
public enum TrayLook { Ready, Refreshing, FeedProblem, NewOffers, Paused }

public static class TrayStatus
{
    // A refresh in progress wins. A feed problem is shown before good news so it is never hidden;
    // a pause shows only when nothing else applies (as in RMPCS). The tooltip lists every state that applies.
    public static TrayLook For(bool refreshing, int newOffers, IReadOnlyCollection<string> failedFeeds, bool paused = false) =>
        refreshing ? TrayLook.Refreshing : failedFeeds.Count > 0 ? TrayLook.FeedProblem : newOffers > 0 ? TrayLook.NewOffers
        : paused ? TrayLook.Paused : TrayLook.Ready;

    public static string Tip(bool refreshing, int newOffers, IReadOnlyCollection<string> failedFeeds, bool paused = false)
    {
        var parts = new List<string>();
        if (refreshing) parts.Add("Refreshing offers");
        if (newOffers > 0) parts.Add(newOffers == 1 ? "1 new offer" : $"{newOffers} new offers");
        if (paused) parts.Add("Auto-refresh paused");
        if (failedFeeds.Count > 0) parts.Add("Feed problem: " + string.Join(", ", failedFeeds.OrderBy(f => f, StringComparer.Ordinal)));
        if (parts.Count == 0) parts.Add("Ready");
        // Windows truncates tray tooltips at 127 characters.
        var text = "LootDrop • " + string.Join(" • ", parts);
        return text.Length <= 127 ? text : text[..124] + "...";
    }

    /// <summary>Badge color for the tray icon, or null for no badge.</summary>
    public static string? BadgeHex(TrayLook look) => look switch
    {
        TrayLook.Refreshing => "#3B82F6",
        TrayLook.FeedProblem => "#F59E0B",
        TrayLook.NewOffers => "#22C55E",
        TrayLook.Paused => "#9CA3AF",
        _ => null
    };
}
