using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LootDrop.Models;
using LootDrop.Services;

namespace LootDrop.Views;

// 0.8.1: "Is it any good?" Steam store info and look-it-up links in Details, plus Hide claimed in Discover.
public partial class MainWindow
{
    // Null in the isolated interface checks (no background work) so they never contact Steam.
    private GameInfoService? _gameInfo;
    private CancellationTokenSource? _gameInfoLookup;
    private bool lookupGameInfo = true;
    private bool hideClaimedInDiscover;

    /// <summary>The last address a look-it-up button opened, for the isolated interface checks.</summary>
    public Uri? LastLookupUri { get; private set; }

    private void LoadGameInfoOptions(LibraryState state)
    {
        lookupGameInfo = state.LookupGameInfo;
        hideClaimedInDiscover = state.HideClaimedInDiscover;
    }

    private void StoreGameInfoOptions(LibraryState state)
    {
        state.LookupGameInfo = lookupGameInfo;
        state.HideClaimedInDiscover = hideClaimedInDiscover;
    }

    private void InitializeGameInfo()
    {
        if (_backgroundWork) _gameInfo = new GameInfoService();
        foreach (var site in GameLinks.Sites)
        {
            var button = new Button { Content = site.Name, Tag = site.Id, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(9, 5) };
            ToolTip.SetTip(button, site.Hint + "\nOpens " + site.Host + " in your browser.");
            AutomationProperties.SetName(button, site.Name + ": " + site.Hint);
            button.Click += LookupSite_Click;
            LookupLinksPanel.Children.Add(button);
        }
        updatingSettingsControls = true;
        LookupGameInfoCheck.IsChecked = lookupGameInfo;
        HideClaimedCheck.IsChecked = hideClaimedInDiscover;
        updatingSettingsControls = false;
        LookupGameInfoCheck.IsCheckedChanged += (_, _) =>
        {
            if (updatingSettingsControls || !_isReady) return;
            lookupGameInfo = LookupGameInfoCheck.IsChecked == true;
            SaveLibrary();
        };
        HideClaimedCheck.IsCheckedChanged += (_, _) =>
        {
            if (updatingSettingsControls || !_isReady) return;
            hideClaimedInDiscover = HideClaimedCheck.IsChecked == true;
            ApplyFilters();
            SaveLibrary();
        };
    }

    /// <summary>Called when Details opens: shows cached store info at once or starts one lookup.</summary>
    private async void ShowGameInfo(GameOffer game)
    {
        _gameInfoLookup?.Cancel();
        _gameInfoLookup = null;
        GameInfoPanel.IsVisible = false; _shownSteamAppId = null;
        LookupStatusText.Text = "Opens in your browser. LootDrop only builds the search address from the game's name.";
        if (!lookupGameInfo) { GameInfoStatusText.Text = "Steam store info is off (Settings › General). Use the buttons below to look this game up."; return; }
        if (_gameInfo == null) { GameInfoStatusText.Text = "Steam store info isn't available in this mode."; return; }
        GameInfoStatusText.Text = "Looking this game up on Steam…";
        var lookup = _gameInfoLookup = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        GameInfo? info;
        try { info = await _gameInfo.LookupAsync(game, lookup.Token); }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested)
        {
            if (ReferenceEquals(_gameInfoLookup, lookup) && OfferDetailsOverlay.DataContext == game) GameInfoStatusText.Text = "Steam didn't answer in time. Close and reopen Details to try again.";
            return;
        }
        catch (Exception) { info = null; if (ReferenceEquals(_gameInfoLookup, lookup) && OfferDetailsOverlay.DataContext == game) { GameInfoStatusText.Text = "Steam store info is unavailable right now."; } return; }
        finally { if (ReferenceEquals(_gameInfoLookup, lookup)) _gameInfoLookup = null; lookup.Dispose(); }
        if (OfferDetailsOverlay.DataContext != game || !OfferDetailsOverlay.IsVisible) return;
        ShowGameInfoResult(game, info);
    }

    private void ShowGameInfoResult(GameOffer game, GameInfo? info)
    {
        _shownSteamAppId = info?.AppId;
        if (info == null)
        {
            GameInfoPanel.IsVisible = false; _shownSteamAppId = null;
            GameInfoStatusText.Text = "No Steam game with exactly this name. It may be on another store only; try the buttons below.";
            return;
        }
        GameInfoStatusText.Text = "";
        GameInfoNameText.Text = info.Name;
        GameInfoScoreText.Text = info.ScoreLine;
        GameInfoMetaText.Text = info.MetaLine;
        GameInfoMetaText.IsVisible = info.MetaLine.Length > 0;
        GameInfoSummaryText.Text = info.Summary;
        GameInfoSummaryText.IsVisible = info.Summary.Length > 0;
        GameInfoMatchText.Text = info.MatchNote;
        GameInfoPanel.IsVisible = true;
    }

    private int? _shownSteamAppId;

    private void LookupSite_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string site } || OfferDetailsOverlay.DataContext is not GameOffer game) return;
        // A Steam app ID is used only when it came from the claim link or an exact-name match shown above.
        var appId = GameInfoService.AppIdFromUrl(game.ClaimUrl) ?? _shownSteamAppId;
        if (!GameLinks.TryBuild(site, game.Title, appId, out var uri)) { LookupStatusText.Text = "This game's name can't be searched."; return; }
        LastLookupUri = uri;
        if (!_backgroundWork) { LookupStatusText.Text = "Would open " + uri.IdnHost + "."; return; }
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            LookupStatusText.Text = "Opened " + uri.IdnHost + " in your browser.";
        }
        catch (Exception) { LookupStatusText.Text = "Couldn't open your browser. The address is " + uri.AbsoluteUri; }
    }

    private void CancelGameInfo()
    {
        _gameInfoLookup?.Cancel();
        _gameInfoLookup = null;
        _shownSteamAppId = null;
    }
}
