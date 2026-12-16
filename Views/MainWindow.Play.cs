using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LootDrop.Models;
using LootDrop.Services;

namespace LootDrop.Views;

// 0.8.2: "Play it". Installed games from Steam, Epic, GOG Galaxy and Ubisoft Connect, Play buttons that hand off
// to the launcher, your own play status and Pick something to play.
public partial class MainWindow
{
    // Null in the isolated interface checks so they never read this PC's launchers.
    private Func<LauncherSources>? _launcherSources;
    private IReadOnlyList<InstalledGame> _installedGames = Array.Empty<InstalledGame>();
    private ILookup<string, InstalledGame> _installedIndex = LauncherLibrary.Index(Array.Empty<InstalledGame>());
    private DateTime _lastLauncherScanUtc = DateTime.MinValue;
    private bool _scanningLaunchers;
    private bool detectInstalledGames = true;
    private bool updatingPlayStatus;

    /// <summary>The last launcher link Play opened, for the isolated interface checks.</summary>
    public Uri? LastLaunchUri { get; private set; }
    public IReadOnlyList<InstalledGame> InstalledGames => _installedGames;

    private void LoadPlayOptions(LibraryState state) => detectInstalledGames = state.DetectInstalledGames;
    private void StorePlayOptions(LibraryState state) => state.DetectInstalledGames = detectInstalledGames;

    private void InitializePlay()
    {
        if (_backgroundWork) _launcherSources = LauncherLibrary.WindowsSources;
        PlayStatusBox.ItemsSource = GameOffer.PlayStatusNames;
        updatingSettingsControls = true;
        DetectInstalledGamesCheck.IsChecked = detectInstalledGames;
        updatingSettingsControls = false;
        DetectInstalledGamesCheck.IsCheckedChanged += (_, _) =>
        {
            if (updatingSettingsControls || !_isReady) return;
            detectInstalledGames = DetectInstalledGamesCheck.IsChecked == true;
            SaveLibrary();
            _ = ScanInstalledGamesAsync();
        };
        PlayStatusBox.SelectionChanged += (_, _) =>
        {
            if (updatingPlayStatus || OfferDetailsOverlay.DataContext is not GameOffer game || !game.IsClaimed) return;
            var index = Math.Clamp(PlayStatusBox.SelectedIndex, 0, GameOffer.PlayStatuses.Length - 1);
            game.PlayStatus = GameOffer.PlayStatuses[index];
            Remember(game);
        };
        Opened += (_, _) => { if (_backgroundWork) _ = ScanInstalledGamesAsync(); };
    }

    /// <summary>Reads the launchers' install lists off the UI thread, then marks claimed games.</summary>
    private async Task ScanInstalledGamesAsync()
    {
        if (!detectInstalledGames || _launcherSources == null)
        {
            _installedGames = Array.Empty<InstalledGame>();
            _installedIndex = LauncherLibrary.Index(_installedGames);
            ApplyInstalledGames();
            return;
        }
        if (_scanningLaunchers) return;
        _scanningLaunchers = true;
        try
        {
            var sources = _launcherSources;
            _installedGames = _backgroundWork ? await Task.Run(() => LauncherLibrary.Scan(sources())) : LauncherLibrary.Scan(sources());
            _installedIndex = LauncherLibrary.Index(_installedGames);
            _lastLauncherScanUtc = DateTime.UtcNow;
        }
        catch (Exception) { _installedGames = Array.Empty<InstalledGame>(); _installedIndex = LauncherLibrary.Index(_installedGames); }
        finally { _scanningLaunchers = false; }
        ApplyInstalledGames();
        if (currentSection == "claimed") ApplyFilters();
    }

    private void ApplyInstalledGames()
    {
        foreach (var game in AllOffers)
            game.Installed = detectInstalledGames && game.IsClaimed ? LauncherLibrary.Match(_installedGames, _installedIndex, game.Title, game.ClaimUrl, game.StoreName) : null;
    }

    /// <summary>Claimed Backlog rescans at most every 30 seconds, so newly installed games show up.</summary>
    private void OnPlaySectionShown(string section)
    {
        PickGameButton.IsVisible = section == "claimed";
        HideClaimedCheck.IsVisible = section is not ("claimed" or "wishlist" or "all");
        if (section == "claimed" && _backgroundWork && DateTime.UtcNow - _lastLauncherScanUtc > TimeSpan.FromSeconds(30)) _ = ScanInstalledGamesAsync();
        else ApplyInstalledGames();
    }

    private void ShowPlayControls(GameOffer game)
    {
        updatingPlayStatus = true;
        PlayStatusBox.SelectedIndex = game.PlayStatusIndex;
        updatingPlayStatus = false;
    }

    private void Play_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameOffer game } || !game.IsClaimed) return;
        var installed = game.Installed;
        var uri = installed?.PlayUri ?? game.InstallUri;
        if (uri == null || !LauncherLibrary.IsLaunchUri(uri)) { StatusText.Text = "No launcher on this PC reports this game as installed."; return; }
        LastLaunchUri = uri;
        // Starting an installed game you haven't begun marks it Playing; you can change it in Details.
        if (installed != null && game.PlayStatus.Length == 0) { game.PlayStatus = "Playing"; Remember(game); }
        var launcher = installed?.Launcher ?? "Steam";
        if (!_backgroundWork) { StatusText.Text = $"Would ask {launcher} to open {game.Title}."; return; }
        try
        {
            Process.Start(new ProcessStartInfo(uri.OriginalString) { UseShellExecute = true })?.Dispose();
            StatusText.Text = installed != null ? $"Asked {launcher} to start {GameInfoService.CleanTitle(game.Title)}." : "Opened Steam's install dialog.";
        }
        catch (Exception) { StatusText.Text = $"Couldn't open {launcher}. Is it still installed?"; }
    }

    private void PickGame_Click(object? sender, RoutedEventArgs e)
    {
        var claimed = AllOffers.Where(g => g.IsClaimed && g.PlayStatus != "Finished").ToList();
        var pool = claimed.Where(g => g.IsInstalled).ToList();
        if (pool.Count == 0) pool = claimed;
        if (pool.Count == 0) { StatusText.Text = "Nothing to pick yet: mark some games claimed, or set finished ones back to Playing."; return; }
        var pick = pool[Random.Shared.Next(pool.Count)];
        StatusText.Text = $"How about {GameInfoService.CleanTitle(pick.Title)}?" + (pick.IsInstalled ? " It's installed and ready." : "");
        Details_Click(new Button { Tag = pick }, new RoutedEventArgs());
    }
}
