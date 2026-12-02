using System;
using System.ComponentModel;
using LootDrop.Services;

namespace LootDrop.Models;

// 0.8.2: installed state and your own play status for claimed games.
public sealed partial class GameOffer
{
    public static readonly string[] PlayStatuses = { "", "Playing", "Finished" };
    public static readonly string[] PlayStatusNames = { "Not started", "Playing", "Finished" };

    private InstalledGame? _installed;
    private string _playStatus = "";

    /// <summary>The launcher copy of this game, when one is installed (found on this PC, never saved).</summary>
    public InstalledGame? Installed
    {
        get => _installed;
        set { if (Equals(_installed, value)) return; _installed = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Installed))); NotifyPresentation(); }
    }

    /// <summary>"", "Playing" or "Finished". Anything else reads as not started.</summary>
    public string PlayStatus
    {
        get => _playStatus;
        set { var v = NormalizePlayStatus(value); if (_playStatus == v) return; _playStatus = v; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PlayStatus))); NotifyPresentation(); }
    }

    public static string NormalizePlayStatus(string? value) => Array.IndexOf(PlayStatuses, value ?? "") >= 0 ? value ?? "" : "";
    public int PlayStatusIndex => Math.Max(0, Array.IndexOf(PlayStatuses, _playStatus));
    public string PlayStatusName => PlayStatusNames[PlayStatusIndex];
    public bool IsInstalled => _installed != null;
    public Uri? InstallUri => _installed == null ? LauncherLibrary.SteamInstallUri(ClaimUrl) : null;
    public bool ShowPlayRow => IsClaimed && (_installed != null || InstallUri != null || _playStatus.Length > 0);
    public bool CanPlay => _installed != null || InstallUri != null;
    public string PlayButtonText => _installed?.ActionLabel ?? (InstallUri != null ? "Install in Steam" : "Not installed");
    public string PlayTooltip => _installed?.ActionHint ?? (InstallUri != null ? "Opens Steam's install dialog for this game." : "No launcher on this PC reports this game as installed.");
    public string InstallBadge => (_installed != null ? "Installed · " + _installed.Launcher : "Not installed") + " · " + PlayStatusName;
}
