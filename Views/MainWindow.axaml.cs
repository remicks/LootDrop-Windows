using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using LootDrop.Models;
using LootDrop.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace LootDrop.Views;

public partial class MainWindow : Window
{
    private static readonly HttpClient ImageHttp = SafeHttp.CreateClient();
    /// <summary>Covers already downloaded this session; a refresh reuses them instead of downloading every cover again.</summary>
    private static readonly CoverCache Covers = new();
    private readonly GamerPowerService _gameService = new();
    private readonly AdditionalGiveawayService _extraService = new();
    private readonly ClaimLinkService _linkService = new();
    private readonly StoreVerificationService _storeVerifier = new();
    private readonly DispatcherTimer _autoRefresh = new() { Interval = TimeSpan.FromMinutes(20) };
    private bool _isLoading;
    private readonly LocalLibraryService _library;
    private readonly ObservableCollection<GameOffer> AllOffers = new();
    private readonly ObservableCollection<GameOffer> VisibleOffers = new();
    private readonly Dictionary<string, SavedGame> _saved = new(StringComparer.Ordinal);
    private readonly ObservableCollection<OfferGroup> VisibleGroups = new();
    private readonly FeedCacheService _cache;
    private readonly IReadOnlyList<FeedProvider> _providers;
    private readonly Dictionary<string, string> _sourceHealth = new();
    private bool _libraryOperation;
    private CancellationTokenSource? _checksCancellation;
    private readonly HashSet<string> selectedPlatforms = new(StringComparer.OrdinalIgnoreCase);
    private bool rememberFiltersOnLaunch;
    private bool minimizeToTray = true;
    private bool closeToTray;
    private bool startWithWindows;
    private bool startInTray;
    private bool registeredStartupTray;
    private bool startupInTrayFromWizard;
    private bool changingTrayPreferences;
    private bool allowExit;
    private bool trayLaunchHandled;
    private bool launchHidden;
    private readonly HashSet<string> selectedStores = new(StringComparer.OrdinalIgnoreCase);
    private bool ctrlHeldForStore;
    private string themeName = "Purple";
    private string customAccentHex = "#A448F4";
    private string customThemeBasePreset = "Purple";
    private readonly List<CustomThemeRecord> customThemes = new();
    private string backgroundImagePath = "";
    private bool updatingColorControls;
    private bool sidebarCollapsed;
    private bool sidebarRight;
    private int windowOpacityPercent = 100;
    private int wallpaperDimPercent = 72;
    private bool lowGraphicsMode;
    private bool forceSoftwareRendering;
    private bool updatingSettingsControls;
    private readonly Dictionary<Button, (string Icon, string Label)> sidebarLabels = new();
    private string currentSection = "discover";
    private bool _isReady;

    public MainWindow() : this(new LocalLibraryService(), enableBackgroundWork: true) { }

    // An isolated store and disabled background work allow safe headless UI validation.
    public MainWindow(LocalLibraryService library, bool enableBackgroundWork, IReadOnlyList<FeedProvider>? providers = null, UpdateService? updateService = null,
        IEnumerable<string>? launchArguments = null)
    {
        _library = library; _backgroundWork = enableBackgroundWork; _hadSavedLibrary = library.HasSavedLibrary;
        var args = (launchArguments ?? Environment.GetCommandLineArgs().Skip(1)).ToArray();
        launchHidden = SingleInstance.WantsTray(args);
        _cache = new FeedCacheService(library.DataDirectory);
        _providers = providers ?? new FeedProvider[]
        {
            new("GamerPower", t => _gameService.GetActiveFreeGamesAsync(t)),
            new("Epic Games", t => _extraService.GetEpicGiveawaysAsync(t)),
            new("CheapShark", t => _extraService.GetCheapSharkFreeDealsAsync(t))
        };
        InitializeComponent();
        InitializeOfferInterface();
        InitializeDesktopDock();
        _updateService = updateService ?? new UpdateService(); InitializeUpdates();
        OffersList.ItemsSource = VisibleGroups;
        sidebarLabels[NavDiscover] = ("⌕", "Discover Games");
        sidebarLabels[NavWishlist] = ("♡", "My Wishlist");
        sidebarLabels[NavClaimed] = ("▣", "Claimed Backlog");
        sidebarLabels[NavAll] = ("▤", "All Games");
        sidebarLabels[NavValuable] = ("★", "Highest Value");
        sidebarLabels[NavRecent] = ("◉", "Recently Added");
        sidebarLabels[NavSettings] = ("⚙", "Settings");
        sidebarLabels[NavThemes] = ("◈", "Themes");
        sidebarLabels[NavStoreSignIn] = ("↗", "Store sign-in");
        sidebarLabels[NavHelp] = ("?", "Help");
        SidebarCollapsedCheck.PropertyChanged += (_, a) =>
        {
            if (a.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty) LayoutPreferencesChanged();
        };
        SidebarPositionBox.SelectionChanged += (_, _) => LayoutPreferencesChanged();
        WindowOpacitySlider.PropertyChanged += (_, a) =>
        {
            if (a.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) AppearancePreferencesChanged(deferSave: true);
        };
        WallpaperDimSlider.PropertyChanged += (_, a) =>
        {
            if (a.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) AppearancePreferencesChanged(deferSave: true);
        };
        LowGraphicsCheck.PropertyChanged += (_, a) =>
        {
            if (a.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty) AppearancePreferencesChanged();
        };
        RendererBox.SelectionChanged += (_, _) => AppearancePreferencesChanged();
        RedSlider.PropertyChanged += SliderColorChanged;
        GreenSlider.PropertyChanged += SliderColorChanged;
        BlueSlider.PropertyChanged += SliderColorChanged;
        // Capture modifier keys during tunnel phase before Button consumes the mouse event.
        AddHandler(InputElement.PointerPressedEvent,
            (_, e) => ctrlHeldForStore = (e.KeyModifiers & KeyModifiers.Control) != 0,
            RoutingStrategies.Tunnel, handledEventsToo: true);
        RememberFiltersCheck.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                RememberFilters_Changed();
        };
        MinimizeToTrayCheck.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                TrayPreferences_Changed();
        };
        CloseToTrayCheck.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                TrayPreferences_Changed();
        };
        StartWithWindowsCheck.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                TrayPreferences_Changed();
        };
        StartInTrayCheck.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                TrayPreferences_Changed();
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WindowStateProperty && WindowState == WindowState.Minimized && MinimizeGoesToTray)
                HideToTray();
        };
        Closing += (_, args) =>
        {
            // Never hold up Windows shutdown or sign-out.
            if (allowExit || args.CloseReason == WindowCloseReason.OSShutdown) { CaptureWindowPlacement(); SaveLibrary(); return; }
            if (closeToTray)
            {
                args.Cancel = true;
                HideToTray();
            }
            else if (confirmExit)
            {
                args.Cancel = true;
                Dispatcher.UIThread.Post(() => _ = RequestExitAsync());
            }
            else { CaptureWindowPlacement(); SaveLibrary(); }
        };
        Opened += (_, _) =>
        {
            if (launchHidden && !trayLaunchHandled)
            {
                trayLaunchHandled = true;
                Dispatcher.UIThread.Post(HideToTray, DispatcherPriority.Loaded);
            }
        };
        try
        {
            var state = _library.Load();
            foreach (var game in state.Games.Where(g => g.Id > 0 && (g.IsWishlisted || g.IsClaimed || g.IsReportedNotFree)))
                _saved[OfferIdentity.Key(game)] = game;
            themeName = state.ThemeName; preferredIcon = state.AppIconKey; _fontKey = state.AppFontKey;
            customAccentHex = state.CustomAccentHex;
            customThemeBasePreset = ThemeCatalog.Resolve(state.CustomThemeBasePreset).Name;
            if (state.CustomThemes != null)
                customThemes.AddRange(state.CustomThemes.Where(t => !string.IsNullOrWhiteSpace(t.Name) && TryHex(t.Hex, out _)));
            backgroundImagePath = state.ThemeBackgroundPath ?? "";
            sidebarCollapsed = state.SidebarCollapsed;
            sidebarRight = state.SidebarRight;
            _dockEnabled = state.DesktopDockEnabled; _dockRight = state.DesktopDockRight;
            _dockMonitor = state.DesktopDockMonitor; _dockWidth = state.DesktopDockWidth;
            themeMode = state.ThemeMode is "Dark" or "Light" ? state.ThemeMode : "Preferred";
            windowOpacityPercent = Math.Clamp(state.WindowOpacityPercent, 65, 100);
            wallpaperDimPercent = Math.Clamp(state.WallpaperDimPercent, 0, 95);
            lowGraphicsMode = state.LowGraphicsMode;
            forceSoftwareRendering = state.ForceSoftwareRendering;
            rememberFiltersOnLaunch = state.RememberFiltersOnLaunch;
            filterPresets.AddRange(state.FilterPresets);
            ShowFilterPresets();
            RememberFiltersCheck.IsChecked = rememberFiltersOnLaunch;
            minimizeToTray = state.MinimizeToTray;
            closeToTray = state.CloseToTray;
            bool? startupInTray = enableBackgroundWork ? WindowsStartupService.GetRegisteredTrayMode() : null;
            startWithWindows = startupInTray.HasValue;
            registeredStartupTray = startupInTray == true;
            startInTray = state.StartInTray;
            // The updater carries its intended window state explicitly; the preference applies to ordinary launches.
            if (PortableUpdater.AfterUpdateProcess(args) == null && !args.Contains("--show-after-setup", StringComparer.OrdinalIgnoreCase))
                launchHidden |= startInTray;
            StartInTrayCheck.IsChecked = startInTray;
            UpdateStartupStatus();
            MinimizeToTrayCheck.IsChecked = minimizeToTray;
            CloseToTrayCheck.IsChecked = closeToTray;
            StartWithWindowsCheck.IsChecked = startWithWindows;
            LoadWindowOptions(state); LoadFeatureOptions(state); LoadGameInfoOptions(state); LoadPlayOptions(state); LoadUpdateOptions(state);

            if (rememberFiltersOnLaunch)
            {
                var platforms = state.SelectedPlatforms is { Count: > 0 }
                    ? state.SelectedPlatforms
                    : state.SelectedPlatform == "All" ? new List<string>() : new List<string> { state.SelectedPlatform };
                foreach (var platform in platforms.Where(IsKnownPlatform)) selectedPlatforms.Add(platform);
                var stored = state.SelectedStores is { Count: > 0 }
                    ? state.SelectedStores
                    : IsKnownStore(state.SelectedStore) && state.SelectedStore != "All"
                        ? new List<string> { state.SelectedStore } : new List<string>();
                foreach (var store in stored.Where(s => IsKnownStore(s) && s != "All")) selectedStores.Add(store);
            }
            // Without an explicit opt-in, start with All Platforms and All Stores.
            SortBox.SelectedIndex = rememberFiltersOnLaunch ? Math.Clamp(state.SortIndex, 0, 3) : 0;
        }
        catch (Exception ex)
        {
            SetSaveFailure(true);
            StatusText.Text = $"Saved library could not be read: {ex.Message}";
        }
        InitializeIconChoices();
        InitializeSuiteThemes();
        InitializeSettingsInterface();
        InitializeWindowOptions(); InitializeFeatures(); InitializeGameInfo(); InitializePlay(); InitializeEasyUpdates();
        _isReady = true;
        ApplyTheme(themeName, customAccentHex, save: false);
        RefreshSavedThemeList();
        updatingSettingsControls = true;
        SidebarCollapsedCheck.IsChecked = sidebarCollapsed;
        SidebarPositionBox.SelectedIndex = sidebarRight ? 1 : 0;
        WindowOpacitySlider.Value = windowOpacityPercent;
        WallpaperDimSlider.Value = wallpaperDimPercent;
        LowGraphicsCheck.IsChecked = lowGraphicsMode;
        RendererBox.SelectedIndex = forceSoftwareRendering ? 1 : 0;
        updatingSettingsControls = false;
        ApplySidebarLayout();
        ApplyAppearancePreferences();
        Classes.Set("reduced-motion", lowGraphicsMode);
        ApplyBackgroundImage();
        UpdateSelectedButtons();
        UpdateStats();
        SeedOfflineOffers();
        ApplyFilters();
        if (!enableBackgroundWork) StatusText.Text = "Offline validation · Synthetic local records only";
        if (enableBackgroundWork)
        {
            _ = LoadGiveawaysAsync();
            _autoRefresh.Tick += async (_, _) =>
            {
                if (!_isLoading) { _refreshTrigger = "Automatic"; await LoadGiveawaysAsync(); }
            };
            ApplyAutoRefresh();
        }
        Closed += (_, _) => { filterSaveTimer?.Stop(); appearanceSaveTimer?.Stop(); ReplaceWallpaper(null); _autoRefresh.Stop(); _checksCancellation?.Cancel(); };
    }

    private DispatcherTimer? appearanceSaveTimer;
    private bool SaveLibrary()
    {
        try
        {
            appearanceSaveTimer?.Stop();
            filterSaveTimer?.Stop();
            var state = new LibraryState
            {
                Games = _saved.Values.OrderBy(g => g.Id).ToList(),
                SidebarCollapsed = sidebarCollapsed,
                SidebarRight = sidebarRight,
                DesktopDockEnabled = _dockEnabled, DesktopDockRight = _dockRight,
                DesktopDockMonitor = _dockMonitor, DesktopDockWidth = _dockWidth,
                WindowOpacityPercent = windowOpacityPercent,
                WallpaperDimPercent = wallpaperDimPercent,
                LowGraphicsMode = lowGraphicsMode,
                ForceSoftwareRendering = forceSoftwareRendering,
                SelectedPlatform = selectedPlatforms.Count == 1 ? selectedPlatforms.First() : "All",
                SelectedPlatforms = selectedPlatforms.OrderBy(x => x).ToList(),
                RememberFiltersOnLaunch = rememberFiltersOnLaunch,
                FilterPresets = filterPresets.ToList(),
                MinimizeToTray = minimizeToTray,
                CloseToTray = closeToTray,
                StartWithWindows = startWithWindows,
                StartInTray = startInTray,
                SelectedStore = selectedStores.Count == 1 ? selectedStores.First() : "All",
                SelectedStores = selectedStores.OrderBy(x => x).ToList(),
                ThemeMode = themeMode,
                ThemeName = themeName, AppIconKey = preferredIcon, AppFontKey = _fontKey,
                CustomAccentHex = customAccentHex,
                CustomThemeBasePreset = customThemeBasePreset,
                CustomThemes = customThemes.ToList(),
                ThemeBackgroundPath = backgroundImagePath,
                SortIndex = Math.Max(0, SortBox.SelectedIndex)
            };
            StoreWindowOptions(state); StoreFeatureOptions(state); StoreGameInfoOptions(state); StorePlayOptions(state); StoreUpdateOptions(state);
            _library.Save(state);
            SetSaveFailure(false);
            LibraryChangedSinceRestore();
            return true;
        }
        catch (Exception ex)
        {
            SetSaveFailure(true);
            StatusText.Text = $"Could not save library: {ex.Message}";
            return false;
        }
    }

    private void SetSaveFailure(bool failed) => LibrarySaveWarning.IsVisible = failed;

    private void RetryLibrarySave_Click(object? sender, RoutedEventArgs e)
    {
        if (_libraryOperation) return;
        if (SaveLibrary()) StatusText.Text = "Library saved.";
    }

    private void Remember(GameOffer game)
    {
        if (game.IsWishlisted || game.IsClaimed || game.IsReportedNotFree)
            _saved[OfferIdentity.Key(game)] = SavedGame.FromOffer(game);
        else
            _saved.Remove(OfferIdentity.Key(game));
        SaveLibrary();
        UpdateStats();
        ApplyFilters();
    }

    // Each provider runs with its own deadline. Failure is reported visibly instead
    // of making the entire discovery page wait or silently look empty.
    private static async Task<(string source, IReadOnlyList<GameOffer> games, string error)> FetchSafely(
        Func<CancellationToken, Task<IReadOnlyList<GameOffer>>> fetch, string source, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var games = FeedCacheService.ValidateLiveBatch(source, await fetch(deadline.Token));
            return (source, games, "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            return (source, Array.Empty<GameOffer>(), "timed out");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"{source} feed unavailable: {ex}");
            return (source, Array.Empty<GameOffer>(), ex.GetType().Name);
        }
    }

    private void UpdateSelectedButtons()
    {
        Button[] nav = { NavDiscover, NavWishlist, NavClaimed, NavAll, NavValuable, NavRecent, NavSettings, NavThemes, NavStoreSignIn, NavHelp };
        Button[] platforms = { PlatformAll, PlatformPC, PlatformAndroid, PlatformPlayStation, PlatformXbox, PlatformIos };
        Button[] stores = { StoreAll, StoreEpic, StoreSteam, StoreDrmFree, StoreGog, StoreItch, StoreUbisoft, StoreCheapShark };
        foreach (var button in nav)
        {
            var active = (button.Tag as string) == currentSection;
            button.Classes.Set("selected", active);
            if (active) button.Background = Resources["AccentBrush"] as IBrush;
            else button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
        }
        foreach (var button in platforms)
        {
            var platform = button.Tag as string;
            var active = platform == "All" ? selectedPlatforms.Count == 0 :
                platform != null && selectedPlatforms.Contains(platform);
            button.Classes.Set("selected", active);
            if (active) button.Background = Resources["AccentBrush"] as IBrush;
            else button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
        }
        foreach (var button in stores)
        {
            var store = button.Tag as string;
            var active = store == "All" ? selectedStores.Count == 0 :
                store != null && selectedStores.Contains(store);
            button.Classes.Set("selected", active);
            if (active) button.Background = Resources["AccentBrush"] as IBrush;
            else button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
        }
    }

    private async Task LoadGiveawaysAsync(string? onlyProvider = null)
    {
        if (_isLoading || _libraryOperation) return;
        var providers = _providers.Where(p => onlyProvider == null || p.Name == onlyProvider).ToArray();
        if (providers.Length == 0) return;
        CloseOfferDetails();
        _isLoading = true;
        if (onlyProvider == null || _checksCancellation is { IsCancellationRequested: true })
        {
            _checksCancellation?.Cancel();
            _checksCancellation?.Dispose();
            _checksCancellation = null;
        }
        _checksCancellation ??= new CancellationTokenSource();
        var token = _checksCancellation.Token;
        RefreshButton.IsEnabled = false;
        FeedRetryButtons.IsEnabled = false;
        SetTrayRefreshing(true);
        StatusText.Text = "Connecting to giveaway feeds…";

        try
        {
            // Preserve saved titles while replacing the previous live feed.
            if (onlyProvider == null)
            {
                foreach (var previous in AllOffers) { previous.IsInLiveFeed = false; previous.CoverImage?.Dispose(); }
                AllOffers.Clear();
                SeedOfflineOffers();
                ApplyFilters();
            }

            var tasks = providers.Select(p => FetchSafely(p.Fetch, p.Name, token)).ToList();
            var errors = new List<string>();
            var failedSources = new List<string>();
            var feedResults = new List<FeedResult>();
            var finished = 0;
            var received = 0;
            var liveGames = new List<GameOffer>();
            var liveKeys = new HashSet<string>(StringComparer.Ordinal);
            while (tasks.Count > 0)
            {
                var completed = await Task.WhenAny(tasks);
                tasks.Remove(completed);
                var (source, offers, error) = await completed;
                if (token.IsCancellationRequested) return;
                finished++;
                if (error.Length != 0) { errors.Add($"{source}: {error}"); failedSources.Add(source); feedResults.Add(new FeedResult { Name = source, Error = error.Length > 64 ? error[..64] : error }); }
                if (error.Length != 0) _feedUnavailable.Add(source);
                else _feedUnavailable.Remove(source);
                if (error.Length == 0)
                {
                    var validOffers = offers.Where(g => g.SourceName == source).Take(500).ToArray();
                    var fetched = DateTime.UtcNow;
                    _feedLastSuccess[source] = fetched;
                    foreach (var offer in validOffers) offer.LastFetchedUtc = fetched;
                    var cacheStatus = "";
                    try { _cache.Save(source, validOffers); }
                    catch { cacheStatus = " · Cache could not be saved"; }
                    _sourceHealth[source] = $"{source}: OK · {validOffers.Length} offers · Last success {DateTime.Now:g}" + cacheStatus;
                    feedResults.Add(new FeedResult { Name = source, Ok = true, Offers = validOffers.Length });
                    offers = validOffers;
                    // A successful empty feed retires its old cached listings immediately.
                    foreach (var oldCached in AllOffers.Where(g => g.SourceName == source && (g.IsCached || onlyProvider != null && g.IsInLiveFeed)).ToArray())
                    {
                        oldCached.CoverImage?.Dispose();
                        oldCached.IsInLiveFeed = false;
                        AllOffers.Remove(oldCached);
                        if (_saved.TryGetValue(OfferIdentity.Key(oldCached), out var remembered)) AllOffers.Add(remembered.ToOffer());
                    }
                }
                else
                {
                    if (onlyProvider != null)
                    {
                        foreach (var previous in AllOffers.Where(g => g.SourceName == source && g.IsInLiveFeed).ToArray())
                        {
                            var cached = SavedGame.FromOffer(previous).ToOffer(cached: true, "STALE · Retry required");
                            cached.LastFetchedUtc = previous.LastFetchedUtc;
                            previous.CoverImage?.Dispose();
                            previous.IsInLiveFeed = false;
                            AllOffers[AllOffers.IndexOf(previous)] = cached;
                        }
                    }
                    _sourceHealth[source] = $"{source}: Unavailable ({error}) · " + CachedAge(source);
                }
                UpdateSourceHealth();

                // Identity keys are computed once per offer and looked up in indexes, not rescanned for every incoming game.
                var index = new OfferIndex(AllOffers);
                var idCounts = new Dictionary<int, int>();
                foreach (var game in offers) idCounts[game.Id] = idCounts.GetValueOrDefault(game.Id) + 1;
                foreach (var game in offers)
                {
                    var key = OfferIdentity.Key(game);
                    if (!liveKeys.Add(key)) continue;
                    liveGames.Add(game);
                    var uniqueId = idCounts[game.Id] == 1;
                    if (!_saved.ContainsKey(key) && game.ProviderId.Length != 0 && uniqueId &&
                        _saved.Remove(OfferIdentity.LegacyKey(game.SourceName, game.Id), out var legacy))
                        _saved[key] = legacy;
                    if (_saved.TryGetValue(key, out var saved))
                    {
                        game.IsWishlisted = saved.IsWishlisted;
                        game.IsClaimed = saved.IsClaimed;
                        game.IsReportedNotFree = saved.IsReportedNotFree;
                        game.PlayStatus = saved.PlayStatus;
                        _saved[key] = SavedGame.FromOffer(game);
                    }
                    // The entry this game replaces: the same identity, or the same provider's listing saved before it had a native ID.
                    // When both exist, the one earlier in the list goes, as before.
                    var old = index.First(key);
                    if (game.ProviderId.Length != 0 && uniqueId && index.FirstWithoutProviderId(game.SourceName, game.Id) is { } unkeyed &&
                        (old == null || (!ReferenceEquals(old, unkeyed) && AllOffers.IndexOf(unkeyed) < AllOffers.IndexOf(old))))
                        old = unkeyed;
                    if (old != null) { AllOffers.Remove(old); index.Remove(old); }
                    AllOffers.Add(game); index.Add(game, key);
                    received++;
                }

                // Paint partial results immediately; never wait for the slowest API.
                ApplyFilters();
                StatusText.Text = $"{finished}/{providers.Length} feeds checked · {received} offers loaded · " +
                    (errors.Count > 0 ? string.Join("; ", errors) : $"Latest: {source}");
            }

            SaveLibrary();
            if (onlyProvider != null)
                failedFeeds = failedFeeds.Where(source => source != onlyProvider).Concat(failedSources).ToArray();
            var added = onlyProvider != null ? 0 : RecordRefreshResult(liveGames.Select(OfferIdentity.Key), failedSources, liveGames.GroupBy(OfferIdentity.Key).ToDictionary(g => g.Key, g => g.First().Title));
            RecordActivity(onlyProvider == null ? _refreshTrigger : $"Retry {onlyProvider}", received, added, feedResults);
            if (received == 0)
            {
                StatusText.Text = errors.Count > 0
                    ? "No live offers received. Cached offers are unverified and cannot be opened. " + string.Join("; ", errors) + ". Saved games remain available."
                    : "All feeds returned zero active giveaways. Try Refresh later.";
                return;
            }

            StatusText.Text = $"{received} offers loaded from {providers.Length} feed(s)" +
                (errors.Count > 0 ? " · Unavailable: " + string.Join("; ", errors) : "") +
                $" · {VisibleOffers.Count} match your current filters";
            _ = VerifyGiveawaysAsync(liveGames, token);
            if (!lowGraphicsMode) _ = LoadCoversAsync(liveGames, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ApplyFilters();
            StatusText.Text = $"Could not load giveaways: {ex.GetType().Name} · {ex.Message}";
            Debug.WriteLine(ex);
        }
        finally
        {
            _isLoading = false;
            RefreshButton.IsEnabled = true;
            FeedRetryButtons.IsEnabled = true;
            SetTrayRefreshing(false);
            UpdateStats();
        }
    }

    /// <summary>
    /// The offers in <see cref="AllOffers"/> by identity key and, for those without a provider ID, by source and numeric ID,
    /// each list in collection order, so merging a feed is linear instead of rescanning the whole list for every game.
    /// </summary>
    private sealed class OfferIndex
    {
        private readonly Dictionary<string, List<GameOffer>> _byKey = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Source, int Id), List<GameOffer>> _withoutProviderId = new();
        private readonly Dictionary<GameOffer, string> _keys = new(ReferenceEqualityComparer.Instance);

        public OfferIndex(IEnumerable<GameOffer> offers) { foreach (var offer in offers) Add(offer, OfferIdentity.Key(offer)); }

        public void Add(GameOffer offer, string key)
        {
            _keys.TryAdd(offer, key);
            Bucket(_byKey, key).Add(offer);
            if (offer.ProviderId.Length == 0) Bucket(_withoutProviderId, (offer.SourceName, offer.Id)).Add(offer);
        }

        public void Remove(GameOffer offer)
        {
            if (!_keys.Remove(offer, out var key)) return;
            if (_byKey.TryGetValue(key, out var same)) same.Remove(offer);
            if (offer.ProviderId.Length == 0 && _withoutProviderId.TryGetValue((offer.SourceName, offer.Id), out var unkeyed)) unkeyed.Remove(offer);
        }

        public GameOffer? First(string key) => _byKey.TryGetValue(key, out var list) && list.Count > 0 ? list[0] : null;
        public GameOffer? FirstWithoutProviderId(string source, int id) =>
            _withoutProviderId.TryGetValue((source, id), out var list) && list.Count > 0 ? list[0] : null;

        private static List<GameOffer> Bucket<TKey>(Dictionary<TKey, List<GameOffer>> map, TKey key) where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<GameOffer>();
            return list;
        }
    }

    private async Task VerifyGiveawaysAsync(IReadOnlyList<GameOffer> games, CancellationToken token)
    {
        // Limit simultaneous checks to avoid burdening storefronts.
        using var gate = new SemaphoreSlim(3);
        int broken = 0, notFree = 0, verified = 0, checkedCount = 0;
        try
        {
            var checks = games.Select(async game =>
            {
                await gate.WaitAsync(token);
                try
                {
                    if (token.IsCancellationRequested) return;
                    if (game.IsExpired)
                    {
                        game.AvailabilityNote = "Expired · Claiming disabled";
                        game.ClaimLinkBroken = true;
                        game.Verification = VerificationResult.Expired;
                        game.PriceEvidence = "Giveaway expiration has passed";
                    }
                    else
                    {
                        var (isBroken, note) = await _linkService.CheckAsync(game.ClaimUrl, token);
                        game.LastAddressCheckUtc = DateTime.UtcNow;
                        if (token.IsCancellationRequested) return;
                        game.AvailabilityNote = note;
                        game.ClaimLinkBroken = isBroken;
                        if (isBroken)
                        {
                            game.Verification = VerificationResult.BrokenLink;
                            game.PriceEvidence = "Unsafe or unsupported claim URL";
                        }
                        else
                        {
                            var (result, detail) = game.SourceName == "CheapShark"
                                ? (VerificationResult.Unverified, "CheapShark reports $0; final store checkout not verified")
                                : await _storeVerifier.VerifyAsync(game, token);
                            if (token.IsCancellationRequested) return;
                            game.Verification = result;
                            game.PriceEvidence = detail;
                            if (result == VerificationResult.VerifiedFree) Interlocked.Increment(ref verified);
                            if (result is VerificationResult.NotFree or VerificationResult.NotGiveaway)
                                Interlocked.Increment(ref notFree);
                        }
                    }
                    game.LinkChecked = true;
                    if (game.ClaimLinkBroken) Interlocked.Increment(ref broken);
                    Interlocked.Increment(ref checkedCount);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    game.Verification = VerificationResult.Unverified;
                    game.PriceEvidence = "Verification failed · Check checkout";
                    Debug.WriteLine($"Verification problem: {ex}");
                }
                finally { gate.Release(); }
            });
            await Task.WhenAll(checks);
            if (token.IsCancellationRequested) return;
            ApplyFilters();
            StatusText.Text = $"{games.Count} {(games.Count == 1 ? "offer" : "offers")} checked · Updated {DateTime.Now:t}";
            ToolTip.SetTip(StatusText, $"{verified} store-confirmed free · {notFree} no longer free/not giveaways · {broken} blocked addresses · {checkedCount} checked. {AutoRefreshDescription} Store checkout still requires your confirmation.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"Validation failed: {ex}"); }
    }

    private static async Task LoadCoversAsync(IEnumerable<GameOffer> games, CancellationToken token)
    {
        using var gate = new SemaphoreSlim(6);
        var tasks = games.Select(async game =>
        {
            if (!UrlSafety.TryImage(game.ImageUrl, out var uri)) return;
            var url = uri.AbsoluteUri;
            await gate.WaitAsync(token);
            try
            {
                if (!Covers.TryGet(url, out var bytes)) bytes = await SafeHttp.GetBytesAsync(ImageHttp, url, SafeImage.MaxBytes, token);
                // Validating and decoding run off the UI thread; only the finished bitmap is handed to the offer.
                var cover = await Task.Run(() => SafeImage.Decode(bytes, 480), token);
                Covers.Add(url, bytes);
                if (token.IsCancellationRequested) cover.Dispose();
                else game.CoverImage = cover;
            }
            catch (Exception ex) { Debug.WriteLine($"Cover unavailable: {ex.Message}"); }
            finally { gate.Release(); }
        });
        try { await Task.WhenAll(tasks); }
        catch (OperationCanceledException) { }
    }

    private void ApplyFilters()
    {
        if (!_isReady) return;
        ApplyInstalledGames();
        var search = SearchBox.Text?.Trim() ?? "";
        var results = AllOffers.Where(game =>
            (currentSection == "wishlist" ? game.IsWishlisted :
             currentSection == "claimed" ? game.IsClaimed :
             currentSection == "all" ? true :
             (game.IsInLiveFeed || game.IsCached) && !game.IsExpired && !game.ClaimLinkBroken && !game.IsReportedNotFree && !game.IsVerificationRejected && !(hideClaimedInDiscover && game.IsClaimed)) &&
            (selectedPlatforms.Count == 0 || selectedPlatforms.Any(platform => PlatformMatches(game.Platforms, platform))) &&
            (selectedStores.Count == 0 || selectedStores.Any(s => StoreMatches(game, s))) &&
            (search.Length == 0 || game.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             game.Description.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             game.Platforms.Contains(search, StringComparison.OrdinalIgnoreCase)));

        results = SortBox.SelectedIndex switch
        {
            1 => results.OrderByDescending(g => g.OriginalValue),
            2 => results.OrderBy(g => g.ExpiresAtUtc ?? DateTime.MaxValue),
            3 => results.OrderBy(g => g.Title),
            _ => results.OrderByDescending(g => g.PublishedAtUtc)
        };
        VisibleOffers.Clear();
        foreach (var game in results) VisibleOffers.Add(game);
        VisibleGroups.Clear();
        foreach (var group in OfferIdentity.Group(VisibleOffers)) VisibleGroups.Add(group);
        EmptyMessage.IsVisible = VisibleOffers.Count == 0;
        UpdateSelectedButtons();
        var platformSummary = selectedPlatforms.Count == 0 ? "All" : string.Join(", ", selectedPlatforms.OrderBy(x => x));
        ActiveFiltersText.Text = $"{VisibleGroups.Count} {(VisibleGroups.Count == 1 ? "title" : "titles")} · {VisibleOffers.Count} {(VisibleOffers.Count == 1 ? "offer" : "offers")}";
        ToolTip.SetTip(ActiveFiltersText, $"Viewing: {currentSection} · Platforms: {platformSummary} · Stores: {(selectedStores.Count == 0 ? "All" : string.Join(", ", selectedStores.OrderBy(s => s)))}");
        var eligible = AllOffers.Where(g => g.IsInLiveFeed && !g.IsExpired && !g.IsReportedNotFree && !g.ClaimLinkBroken && !g.IsVerificationRejected).ToList();
        FilterSummary.Text = $"Live platform counts: PC {eligible.Count(g => PlatformMatches(g.Platforms, "PC"))}  ·  Android {eligible.Count(g => PlatformMatches(g.Platforms, "Android"))}  ·  PlayStation {eligible.Count(g => PlatformMatches(g.Platforms, "PlayStation"))}  ·  Xbox {eligible.Count(g => PlatformMatches(g.Platforms, "Xbox"))}  ·  iOS {eligible.Count(g => PlatformMatches(g.Platforms, "iOS"))}  ·  GOG {eligible.Count(g => StoreMatches(g, "GOG"))}";
        ToolTip.SetTip(PlatformAll, FilterSummary.Text + "\nSelect one or more platform buttons; All clears this category.");
        EmptyMessage.Text = currentSection switch
        {
            "wishlist" => "Your wishlist is empty or does not match your filters.",
            "claimed" => "No claimed games yet, or none match your filters.",
            "all" => "No games have been loaded or saved yet.",
            _ => AllOffers.Any(g => g.IsInLiveFeed)
                ? "No games match the selected filters. Choose All Platforms and All Stores to see everything."
                : "No live giveaways have loaded. Check the feed status above, or try Refresh."
        };
        UpdateStats();
    }

    private static bool PlatformMatches(string platforms, string selected)
    {
        if (selected == "All") return true;
        var tokens = platforms.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return selected switch
        {
            "PC" => tokens.Any(p => p.Equals("PC", StringComparison.OrdinalIgnoreCase)),
            "PlayStation" => tokens.Any(p => p.Contains("PlayStation", StringComparison.OrdinalIgnoreCase) || p.Equals("PS4", StringComparison.OrdinalIgnoreCase) || p.Equals("PS5", StringComparison.OrdinalIgnoreCase)),
            "Xbox" => tokens.Any(p => p.Contains("Xbox", StringComparison.OrdinalIgnoreCase)),
            "Android" => tokens.Any(p => p.Equals("Android", StringComparison.OrdinalIgnoreCase)),
            "iOS" => tokens.Any(p => p.Equals("iOS", StringComparison.OrdinalIgnoreCase)),
            _ => tokens.Any(p => p.Contains(selected, StringComparison.OrdinalIgnoreCase))
        };
    }

    private static bool StoreMatches(GameOffer game, string selected)
    {
        if (selected == "All") return true;

        if (selected == "Epic Games")
            return game.StoreName.Equals("Epic Games", StringComparison.OrdinalIgnoreCase);

        if (selected == "GOG")
            return game.StoreName.Equals("GOG", StringComparison.OrdinalIgnoreCase);

        if (selected == "CheapShark")
            return game.SourceName.Equals("CheapShark", StringComparison.OrdinalIgnoreCase);

        if (selected == "DRM-Free")
            return game.StoreName.Equals("DRM-Free", StringComparison.OrdinalIgnoreCase) ||
                   game.Platforms.Contains("DRM-Free", StringComparison.OrdinalIgnoreCase);

        return game.StoreName.Equals(selected, StringComparison.OrdinalIgnoreCase) ||
               game.Platforms.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                   .Any(p => p.Contains(selected, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateStats()
    {
        AvailableCount.Text = AllOffers.Count(g => g.IsInLiveFeed && !g.IsExpired && !g.ClaimLinkBroken && !g.IsReportedNotFree).ToString(CultureInfo.CurrentCulture);
        WishlistCount.Text = _saved.Values.Count(g => g.IsWishlisted).ToString(CultureInfo.CurrentCulture);
        // Only one advertised value per distinct game title, even across API sources.
        // Keep the largest available advertised retail price, not a sum of duplicate offers.
        var uniqueSavings = AllOffers
            .Where(g => g.IsInLiveFeed && !g.IsExpired && !g.ClaimLinkBroken &&
                        !g.IsReportedNotFree && !g.IsVerificationRejected && g.OriginalValue > 0)
            .GroupBy(g => SavingsTitleKey(g.Title))
            .Sum(group => group.Max(g => g.OriginalValue));
        SavingsCount.Text = uniqueSavings.ToString("C2", CultureInfo.CurrentCulture);
    }

    private static string SavingsTitleKey(string title)
    {
        // Strip only a trailing storefront/key tag, never edition/DLC identifiers.
        var cleaned = Regex.Replace(title.Trim(),
            @"\s*(?:\((?:Steam|Epic Games|GOG)(?: Key)?\)|\[(?:Steam|Epic Games|GOG)(?: Key)?\]|[-–]\s*(?:Steam|Epic Games|GOG)\s+Key)\s*$",
            "", RegexOptions.IgnoreCase);
        var normalized = Regex.Replace(cleaned.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        return normalized.Length == 0 ? title.ToLowerInvariant() : normalized;
    }

    private static bool IsKnownPlatform(string platform) =>
        platform is "PC" or "Android" or "PlayStation" or "Xbox" or "iOS";

    private static bool IsKnownStore(string store) =>
        store is "All" or "Epic Games" or "Steam" or "DRM-Free" or "GOG" or "Itch.io" or "Ubisoft" or "CheapShark";

    private void Platform_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string platform }) return;
        if (platform == "All") selectedPlatforms.Clear();
        else if (IsKnownPlatform(platform))
        {
            if (!selectedPlatforms.Add(platform)) selectedPlatforms.Remove(platform);
        }
        QueueFilterSave();
        ApplyFilters();
    }
    private void Store_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string store }) return;
        if (store == "All") selectedStores.Clear();
        else if (IsKnownStore(store))
        {
            if (!ctrlHeldForStore)
            {
                selectedStores.Clear();
                selectedStores.Add(store);
            }
            else if (!selectedStores.Add(store)) selectedStores.Remove(store);
        }
        ctrlHeldForStore = false;
        QueueFilterSave();
        ApplyFilters();
    }
    private void RememberFilters_Changed()
    {
        if (!_isReady) return;
        rememberFiltersOnLaunch = RememberFiltersCheck.IsChecked == true;
        QueueFilterSave();
        ApplyFilters();
    }

    private void TrayPreferences_Changed()
    {
        if (!_isReady || changingTrayPreferences) return;
        var newMinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        var newCloseToTray = CloseToTrayCheck.IsChecked == true;
        var newStartWithWindows = StartWithWindowsCheck.IsChecked == true;
        var newStartInTray = StartInTrayCheck.IsChecked == true;

        if (startWithWindows != newStartWithWindows || startInTray != newStartInTray)
        {
            try
            {
                var startupTray = newStartInTray || startupInTrayFromWizard;
                if (_backgroundWork && (newStartWithWindows || startWithWindows))
                    WindowsStartupService.SetEnabled(newStartWithWindows, startupTray);
                startWithWindows = newStartWithWindows;
                registeredStartupTray = newStartWithWindows && startupTray;
                startInTray = newStartInTray;
                UpdateStartupStatus();
            }
            catch (Exception ex)
            {
                StartupStatusText.Text = $"Windows startup setting could not be changed: {ex.Message}";
                changingTrayPreferences = true;
                try { StartWithWindowsCheck.IsChecked = startWithWindows; StartInTrayCheck.IsChecked = startInTray; }
                finally { changingTrayPreferences = false; }
            }
        }
        minimizeToTray = newMinimizeToTray;
        closeToTray = newCloseToTray;
        SaveLibrary();
    }

    private void UpdateStartupStatus() => StartupStatusText.Text = !startWithWindows
        ? "Off: LootDrop will not start automatically with Windows."
        : registeredStartupTray || startInTray ? "LootDrop will start in the tray when you sign in." : "LootDrop will open when you sign in.";

    private void HideToTray()
    {
        CaptureWindowPlacement();
        if (rememberWindow && _isReady) SaveLibrary();
        _desktopDock?.Suspend();
        ShowInTaskbar = false;
        Hide();
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = showTaskbarButton;
        if (WindowState == WindowState.Minimized) WindowState = savedWindowMaximized ? WindowState.Maximized : WindowState.Normal;
        Show();
        Activate();
        KeepWindowReachable();
    }

    public void OpenSettingsFromTray()
    {
        RestoreFromTray();
        NavigateTo("settings");
    }

    public void AllowExit() => allowExit = true;

    private static readonly IReadOnlyDictionary<string, ThemePalette> ThemePresets = ThemeCatalog.Presets;

    private static bool TryHex(string? value, out Color color)
    {
        color = default;
        if (value is null || !System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), "^#[0-9A-Fa-f]{6}$")) return false;
        color = Color.Parse(value.Trim());
        return true;
    }

    private string? accentDraft, presetDraft, themeModeDraft;
    private string themeMode = "Preferred";
    private bool syncingThemeMode;
    private string? renderedBackgroundPreset;
    private bool HighContrast => Application.Current?.PlatformSettings?.GetColorValues().ContrastPreference.ToString() == "High";

    private void ApplyTheme(string name, string customHex, bool save)
    {
        var isCustom = name.Equals("Custom", StringComparison.OrdinalIgnoreCase);
        if (!isCustom && !ThemePresets.ContainsKey(name)) name = "Purple";
        var hex = isCustom ? customHex : ThemePresets[name].Hex;
        if (!TryHex(hex, out var color))
        {
            name = "Purple";
            hex = ThemePresets[name].Hex;
            color = Color.Parse(hex);
        }
        accentDraft = presetDraft = themeModeDraft = null;
        SyncThemeMode();
        PaletteTransferStatus.Text = "";
        themeName = name;
        customAccentHex = customHex;
        if (!isCustom) customThemeBasePreset = name;
        RenderPalette(isCustom ? customThemeBasePreset : name, hex);
        var iconKey = ApplyResolvedIcon(isCustom ? ClosestIcon(color) : ThemePresets[name].Icon);
        ThemeStatusText.Text = $"Active: {ThemeCatalog.DisplayName(name)} · Accent {hex.ToUpperInvariant()} · {iconKey} icon";
        ThemeErrorText.Text = "";
        SyncAccentControls(hex, color);
        ApplyAccentPreviewButton.IsEnabled = DiscardAccentPreviewButton.IsEnabled = false;
        UpdateSelectedButtons();
        if (save) SaveLibrary();
    }

    private void RenderPalette(string baseName, string hex)
    {
        var palette = ThemeCatalog.Resolve(baseName, themeModeDraft ?? themeMode) with { Hex = hex };
        if (HighContrast)
            palette = palette with { IsLight = false, Hex = "#FFFF00", Background = "#000000", Sidebar = "#000000", Panel = "#000000",
                Card = "#000000", Input = "#000000", Text = "#FFFFFF", Muted = "#FFFFFF" };
        RequestedThemeVariant = palette.IsLight ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
        foreach (var brush in ThemeCatalog.Brushes(palette))
            Resources[brush.Key] = new SolidColorBrush(Color.Parse(brush.Value));
        foreach (var key in new[] { "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed" })
            Resources[key] = Resources["AccentBrush"];
        var backgroundPreset = ThemeCatalog.BundledBackground(baseName);
        if (renderedBackgroundPreset != backgroundPreset)
        {
            renderedBackgroundPreset = backgroundPreset;
            if (string.IsNullOrWhiteSpace(backgroundImagePath)) ApplyBackgroundImage();
        }
        UpdateWallpaperOverlay();
        UpdateSelectedButtons();
    }

    private void InitializeSuiteThemes()
    {
        foreach (var item in ThemeCatalog.Presets.Values)
        {
            var swatches = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
            foreach (var color in new[] { item.Background, item.Hex, item.Text })
                swatches.Children.Add(new Border { Width = 22, Height = 10, CornerRadius = new CornerRadius(2),
                    Background = new SolidColorBrush(Color.Parse(color)) });
            var label = ThemeCatalog.DisplayName(item.Name);
            var button = new Button { Tag = item.Name, MinWidth = 145, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Content = new StackPanel { Spacing = 5, Children = { swatches, new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } } } };
            Avalonia.Automation.AutomationProperties.SetName(button, "Preview " + label);
            button.Click += ThemePreset_Click;
            SuiteThemeButtons.Children.Add(button);
        }
        SyncThemeMode();
        if (Application.Current?.PlatformSettings is { } settings)
        {
            void Repaint(object? _, Avalonia.Platform.PlatformColorValues value)
            {
                if (_isReady) Dispatcher.UIThread.Post(() => { RenderThemeDraft(); ApplyBackgroundImage(); });
            }
            settings.ColorValuesChanged += Repaint;
            Closed += (_, _) => settings.ColorValuesChanged -= Repaint;
        }
    }

    private void SyncThemeMode()
    {
        syncingThemeMode = true;
        try { ThemeModeBox.SelectedIndex = (themeModeDraft ?? themeMode) switch { "Dark" => 1, "Light" => 2, _ => 0 }; }
        finally { syncingThemeMode = false; }
    }

    private void ThemeMode_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || syncingThemeMode) return;
        var selected = ThemeModeBox.SelectedIndex switch { 1 => "Dark", 2 => "Light", _ => "Preferred" };
        themeModeDraft = selected == themeMode ? null : selected;
        RenderThemeDraft();
        var active = accentDraft != null || presetDraft != null || themeModeDraft != null;
        ApplyAccentPreviewButton.IsEnabled = DiscardAccentPreviewButton.IsEnabled = active;
        ThemeStatusText.Text = active ? "Previewing appearance. Save or discard the preview." : "Saved appearance.";
    }

    private void RenderThemeDraft()
    {
        var key = presetDraft ?? (themeName == "Custom" ? customThemeBasePreset : themeName);
        var hex = accentDraft ?? (presetDraft == null && themeName == "Custom" ? customAccentHex : ThemeCatalog.Resolve(key).Hex);
        RenderPalette(key, hex);
    }

    private void SyncAccentControls(string hex, Color color)
    {
        updatingColorControls = true;
        try
        {
            CustomColorSwatch.Background = new SolidColorBrush(color);
            CustomHexBox.Text = hex.ToUpperInvariant();
            RedBox.Text = color.R.ToString();
            GreenBox.Text = color.G.ToString();
            BlueBox.Text = color.B.ToString();
            RedSlider.Value = color.R;
            GreenSlider.Value = color.G;
            BlueSlider.Value = color.B;
        }
        finally { updatingColorControls = false; }
    }

    private void PreviewAccent(string hex)
    {
        if (!TryHex(hex, out var color)) return;
        accentDraft = hex.Trim().ToUpperInvariant();
        PaletteTransferStatus.Text = "";
        RenderPalette(presetDraft ?? customThemeBasePreset, accentDraft);
        SyncAccentControls(accentDraft, color);
        ThemeErrorText.Text = $"Previewing {accentDraft}. Save accent to keep it, or Discard preview.";
        ApplyAccentPreviewButton.IsEnabled = DiscardAccentPreviewButton.IsEnabled = true;
    }

    private void ApplyAccentPreview_Click(object? sender, RoutedEventArgs e)
    {
        if (accentDraft == null && presetDraft == null && themeModeDraft == null) return;
        var previousTheme = themeName;
        var previousHex = customAccentHex;
        var previousBase = customThemeBasePreset;
        var previousMode = themeMode;
        var chosenMode = themeModeDraft;
        var chosenPreset = presetDraft;
        var chosenAccent = accentDraft;
        if (chosenAccent != null && chosenPreset != null) customThemeBasePreset = chosenPreset;
        if (chosenMode != null) themeMode = chosenMode;
        ApplyTheme(chosenAccent == null ? chosenPreset ?? previousTheme : "Custom", chosenAccent ?? customAccentHex, save: false);
        if (SaveLibrary())
        {
            PaletteTransferStatus.Text = chosenAccent == null ? "Theme saved." : "Accent saved.";
            return;
        }
        customThemeBasePreset = previousBase;
        themeMode = previousMode;
        ApplyTheme(previousTheme, previousHex, save: false);
        themeModeDraft = chosenMode; SyncThemeMode();
        if (chosenPreset != null) PreviewPreset(chosenPreset);
        if (chosenAccent != null) PreviewAccent(chosenAccent);
        if (chosenMode != null) { RenderThemeDraft(); ApplyAccentPreviewButton.IsEnabled = DiscardAccentPreviewButton.IsEnabled = true; }
        PaletteTransferStatus.Text = chosenAccent == null
            ? "Theme could not be saved. Your preview is still available to retry or discard."
            : "Accent could not be saved. Your preview is still available to retry or discard.";
    }

    private void PreviewPreset(string name)
    {
        if (!ThemePresets.TryGetValue(name, out var palette)) return;
        presetDraft = name;
        accentDraft = null;
        PaletteTransferStatus.Text = "";
        RenderPalette(name, palette.Hex);
        SyncAccentControls(palette.Hex, Color.Parse(palette.Hex));
        ThemeStatusText.Text = $"Previewing {ThemeCatalog.DisplayName(name)}. Save preview or discard to keep your saved appearance.";
        ThemeErrorText.Text = "";
        ApplyAccentPreviewButton.IsEnabled = DiscardAccentPreviewButton.IsEnabled = true;
    }
    private void DiscardAccentPreview_Click(object? sender, RoutedEventArgs e) => ApplyTheme(themeName, customAccentHex, save: false);

    public void ApplySavedIcon()
    {
        var activeTheme = presetDraft ?? themeName;
        var activeAccent = accentDraft ?? (activeTheme == "Custom" ? customAccentHex : null);
        var iconKey = activeAccent != null && TryHex(activeAccent, out var col)
            ? ClosestIcon(col)
            : ThemePresets.TryGetValue(activeTheme, out var preset) ? preset.Icon : "purple";
        ApplyResolvedIcon(iconKey);
    }

    private static string ClosestIcon(Color chosen)
    {
        var best = "purple";
        var distance = double.MaxValue;
        foreach (var entry in ThemePresets)
        {
            var c = Color.Parse(entry.Value.Hex);
            var d = Math.Pow(chosen.R - c.R, 2) + Math.Pow(chosen.G - c.G, 2) + Math.Pow(chosen.B - c.B, 2);
            if (d < distance) { distance = d; best = entry.Value.Icon; }
        }
        return best;
    }

    private void ThemePreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name }) PreviewPreset(name);
    }

    private void ApplyCustomHex_Click(object? sender, RoutedEventArgs e)
    {
        if (!TryHex(CustomHexBox.Text, out _))
        { ThemeErrorText.Text = "Enter a valid six-digit HEX code like #42BFFF."; return; }
        PreviewAccent(CustomHexBox.Text!);
    }

    private void ApplyCustomRgb_Click(object? sender, RoutedEventArgs e)
    {
        if (!byte.TryParse(RedBox.Text, out var r) || !byte.TryParse(GreenBox.Text, out var g) ||
            !byte.TryParse(BlueBox.Text, out var b))
        { ThemeErrorText.Text = "RGB values must each be whole numbers from 0 to 255."; return; }
        PreviewAccent($"#{r:X2}{g:X2}{b:X2}");
    }

    private void SliderColorChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || updatingColorControls || !_isReady)
            return;
        var r = (byte)Math.Clamp((int)Math.Round(RedSlider.Value), 0, 255);
        var g = (byte)Math.Clamp((int)Math.Round(GreenSlider.Value), 0, 255);
        var b = (byte)Math.Clamp((int)Math.Round(BlueSlider.Value), 0, 255);
        PreviewAccent($"#{r:X2}{g:X2}{b:X2}");
    }

    private void RefreshSavedThemeList()
    {
        var current = SavedThemesBox.SelectedItem as string;
        SavedThemesBox.ItemsSource = customThemes.Select(t => t.Name).OrderBy(t => t).ToList();
        if (current != null && customThemes.Any(t => t.Name == current)) SavedThemesBox.SelectedItem = current;
    }

    private void SaveCustomTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (accentDraft != null || presetDraft != null || themeModeDraft != null) { CustomThemeStatusText.Text = "Save or discard the appearance preview first."; return; }
        var name = CustomThemeNameBox.Text?.Trim() ?? "";
        if (name.Length is < 1 or > 45)
        { CustomThemeStatusText.Text = "Give your theme a name between 1 and 45 characters."; return; }
        var hex = themeName == "Custom" ? customAccentHex : ThemePresets[themeName].Hex;
        var record = customThemes.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (record == null) customThemes.Add(new CustomThemeRecord { Name = name, Hex = hex, BackgroundPath = backgroundImagePath, BasePreset = customThemeBasePreset });
        else { record.Hex = hex; record.BackgroundPath = backgroundImagePath; record.BasePreset = customThemeBasePreset; }
        RefreshSavedThemeList();
        SavedThemesBox.SelectedItem = name;
        CustomThemeStatusText.Text = $"Saved {name} ({hex}).";
        SaveLibrary();
    }

    private void LoadSavedTheme_Click(object? sender, RoutedEventArgs e)
    {
        var record = customThemes.FirstOrDefault(t => t.Name == SavedThemesBox.SelectedItem as string);
        if (record == null) { CustomThemeStatusText.Text = "Select a saved theme first."; return; }
        customThemeBasePreset = ThemeCatalog.Resolve(record.BasePreset).Name;
        ApplyTheme("Custom", record.Hex, save: false);
        backgroundImagePath = record.BackgroundPath;
        ApplyBackgroundImage();
        SaveLibrary();
        CustomThemeStatusText.Text = $"Loaded {record.Name} and its background.";
    }

    private void DeleteSavedTheme_Click(object? sender, RoutedEventArgs e)
    {
        var record = customThemes.FirstOrDefault(t => t.Name == SavedThemesBox.SelectedItem as string);
        if (record == null) { CustomThemeStatusText.Text = "Select a saved theme first."; return; }
        customThemes.Remove(record);
        RefreshSavedThemeList();
        CustomThemeStatusText.Text = $"Deleted saved theme {record.Name}.";
        SaveLibrary();
    }

    private void ReplaceWallpaper(Avalonia.Media.Imaging.Bitmap? replacement)
    {
        var previous = ThemeBackgroundImage.Source;
        ThemeBackgroundImage.Source = replacement;
        if (!ReferenceEquals(previous, replacement)) (previous as IDisposable)?.Dispose();
    }

    private void ApplyBackgroundImage()
    {
        if (!HighContrast && string.IsNullOrWhiteSpace(backgroundImagePath) && renderedBackgroundPreset is { } background)
        {
            using var bundled = Avalonia.Platform.AssetLoader.Open(new Uri("avares://LootDrop/Assets/SuiteBackgrounds/" + background));
            ReplaceWallpaper(new Bitmap(bundled));
            ThemeBackgroundImage.IsVisible = !lowGraphicsMode;
            ThemeBackgroundOverlay.IsVisible = ThemeBackgroundImage.IsVisible;
            BackgroundStatusText.Text = lowGraphicsMode ? "Wallpaper disabled by low graphics mode." : "Using the bundled theme background.";
            UpdateWallpaperOverlay();
            return;
        }
        if (HighContrast || string.IsNullOrWhiteSpace(backgroundImagePath))
        {
            ReplaceWallpaper(null);
            ThemeBackgroundImage.IsVisible = false;
            ThemeBackgroundOverlay.IsVisible = false;
            BackgroundStatusText.Text = "No background image selected.";
            return;
        }
        try
        {
            var fullPath = SafeImage.BackgroundPath(backgroundImagePath);
            using var imageFile = File.OpenRead(fullPath);
            if (imageFile.Length > SafeImage.MaxBytes) throw new IOException("Image exceeds 4 MiB.");
            using var imageBytes = new MemoryStream();
            imageFile.CopyTo(imageBytes);
            ReplaceWallpaper(SafeImage.Decode(imageBytes.ToArray(), 1920));
            ThemeBackgroundImage.IsVisible = !lowGraphicsMode;
            ThemeBackgroundOverlay.IsVisible = !lowGraphicsMode;
            BackgroundStatusText.Text = lowGraphicsMode ? "Wallpaper disabled by low graphics mode." : $"Using: {Path.GetFileName(backgroundImagePath)}";
            UpdateWallpaperOverlay();
        }
        catch (Exception ex)
        {
            ReplaceWallpaper(null);
            ThemeBackgroundImage.IsVisible = false;
            ThemeBackgroundOverlay.IsVisible = false;
            BackgroundStatusText.Text = $"Could not load image: {ex.Message}";
        }
    }

    private async void ChooseBackground_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose LootDrop background",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Image files") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" } } }
            });
            if (files.Count == 0) return;
            var source = files[0];
            var ext = Path.GetExtension(source.Name).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp"))
            { BackgroundStatusText.Text = "Choose a PNG, JPG or WebP image."; return; }
            var folder = Path.Combine(AppPaths.DataRoot, "Backgrounds");
            var destination = SafeImage.BackgroundPath(Path.Combine(folder, $"theme-background-{Guid.NewGuid():N}{ext}"));
            Directory.CreateDirectory(folder);
            await using (var input = await source.OpenReadAsync())
            {
                var bytes = await SafeHttp.ReadLimitedAsync(input, SafeImage.MaxBytes, CancellationToken.None);
                using var validated = SafeImage.Decode(bytes, 1920);
                await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await output.WriteAsync(bytes);
            }
            backgroundImagePath = destination;
            ApplyBackgroundImage();
            SaveLibrary();
        }
        catch (Exception ex) { BackgroundStatusText.Text = $"Image selection failed: {ex.Message}"; }
    }

    private void RemoveBackground_Click(object? sender, RoutedEventArgs e)
    {
        backgroundImagePath = "";
        ApplyBackgroundImage();
        SaveLibrary();
    }

    private void ToggleSidebar_Click(object? sender, RoutedEventArgs e)
    {
        sidebarCollapsed = !sidebarCollapsed;
        updatingSettingsControls = true;
        SidebarCollapsedCheck.IsChecked = sidebarCollapsed;
        updatingSettingsControls = false;
        ApplySidebarLayout();
        SaveLibrary();
    }

    private void LayoutPreferencesChanged()
    {
        if (!_isReady || updatingSettingsControls) return;
        sidebarCollapsed = SidebarCollapsedCheck.IsChecked == true;
        sidebarRight = SidebarPositionBox.SelectedIndex == 1;
        ApplySidebarLayout();
        SaveLibrary();
    }

    private void ApplySidebarLayout()
    {
        if (_dockAppearance) return;
        UpdateSettingsNavigation();
        ApplyNavigationColumns();

        SidebarLogo.IsVisible = !sidebarCollapsed; DeveloperBrand.IsVisible = !sidebarCollapsed;
        SidebarTagline.IsVisible = !sidebarCollapsed;
        SidebarMainHeader.IsVisible = !sidebarCollapsed;
        SidebarCollectionHeader.IsVisible = !sidebarCollapsed;
        SidebarPreferencesHeader.IsVisible = !sidebarCollapsed;
        SidebarStatus.IsVisible = !sidebarCollapsed;

        // Brand and menu use identical horizontal insets so their buttons line up.
        SidebarBrand.Margin = sidebarCollapsed
            ? new Thickness(8, 12, 8, 6)
            : new Thickness(12, 16, 12, 8);
        SidebarNavigation.Margin = sidebarCollapsed
            ? new Thickness(8, 0, 8, 0)
            : new Thickness(12, 0, 12, 0);

        ConfigureSidebarButton(SidebarToggleButton, "☰", "Collapse", sidebarCollapsed);
        Avalonia.Automation.AutomationProperties.SetName(SidebarToggleButton, sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar");
        ToolTip.SetTip(SidebarToggleButton, sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar");
        foreach (var entry in sidebarLabels)
            ConfigureSidebarButton(entry.Key, entry.Value.Icon, entry.Value.Label, sidebarCollapsed);
    }

    private static void ConfigureSidebarButton(Button button, string icon, string label, bool collapsed)
    {
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = collapsed
            ? Avalonia.Layout.HorizontalAlignment.Center
            : Avalonia.Layout.HorizontalAlignment.Left;
        button.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center;
        button.Height = 44;
        button.Padding = new Thickness(collapsed ? 3 : 9, 0);
        button.Margin = new Thickness(3, 2);

        var line = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = collapsed ? 0 : 9,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = collapsed
                ? Avalonia.Layout.HorizontalAlignment.Center
                : Avalonia.Layout.HorizontalAlignment.Left
        };
        line.Children.Add(new TextBlock
        {
            Text = icon,
            FontFamily = new FontFamily("Segoe UI Symbol"),
            FontSize = collapsed ? 23 : 19,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Width = collapsed ? 28 : 25,
            TextAlignment = Avalonia.Media.TextAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        });
        if (!collapsed)
        {
            line.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
        }
        button.Content = line;
    }

    private void AppearancePreferencesChanged(bool deferSave = false)
    {
        if (!_isReady || updatingSettingsControls) return;
        windowOpacityPercent = Math.Clamp((int)Math.Round(WindowOpacitySlider.Value), 65, 100);
        wallpaperDimPercent = Math.Clamp((int)Math.Round(WallpaperDimSlider.Value), 0, 95);
        lowGraphicsMode = LowGraphicsCheck.IsChecked == true;
        forceSoftwareRendering = RendererBox.SelectedIndex == 1;
        ApplyAppearancePreferences();
        Classes.Set("reduced-motion", lowGraphicsMode);
        // Reload the wallpaper only when the low-graphics visibility setting changes.
        ThemeBackgroundImage.IsVisible = !lowGraphicsMode && !HighContrast && ThemeBackgroundImage.Source != null;
        ThemeBackgroundOverlay.IsVisible = ThemeBackgroundImage.IsVisible;
        if (lowGraphicsMode)
        {
            // Release the native bitmaps now, as the refresh paths do, instead of leaving them to the finalizer.
            foreach (var offer in AllOffers) { var cover = offer.CoverImage; offer.CoverImage = null; cover?.Dispose(); }
        }
        if (!deferSave) { SaveLibrary(); return; }
        // One dispatcher writer: immediate saves (including exit and updater handoff) cancel
        // this pending write and capture the latest appearance values in the same snapshot.
        if (appearanceSaveTimer == null)
        {
            appearanceSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            appearanceSaveTimer.Tick += (_, _) => SaveLibrary();
        }
        appearanceSaveTimer.Stop();
        appearanceSaveTimer.Start();
    }

    private void ApplyAppearancePreferences()
    {
        Opacity = windowOpacityPercent / 100.0;
        WindowOpacityLabel.Text = $"{windowOpacityPercent}%";
        WallpaperDimLabel.Text = $"{wallpaperDimPercent}% dimmed";
        UpdateWallpaperOverlay();
    }

    private void UpdateWallpaperOverlay()
    {
        var scrim = renderedBackgroundPreset != null && string.IsNullOrWhiteSpace(backgroundImagePath) ? Math.Max(82, wallpaperDimPercent) : wallpaperDimPercent;
        var alpha = (byte)Math.Clamp((int)Math.Round(scrim * 255.0 / 100), 0, 255);
        var baseColor = (Resources["AppBackgroundBrush"] as SolidColorBrush)?.Color ?? Color.Parse(ThemeCatalog.Resolve(customThemeBasePreset).Background);
        ThemeBackgroundOverlay.Background = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
    }

    private void ClearFilters_Click(object? sender, RoutedEventArgs e)
    {
        selectedPlatforms.Clear();
        selectedStores.Clear();
        SearchBox.Text = "";
        SortBox.SelectedIndex = 0;
        QueueFilterSave();
        ApplyFilters();
    }

    private void Search_TextChanged(object? sender, TextChangedEventArgs e) => ApplyFilters();
    private void Sort_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_isReady && !loadingFilterPreset) { QueueFilterSave(); ApplyFilters(); }
    }
    private void Wishlist_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GameOffer game }) { game.IsWishlisted = !game.IsWishlisted; Remember(game); }
    }
    private void MarkClaimed_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GameOffer game }) { game.IsClaimed = !game.IsClaimed; Remember(game); }
    }
    private void ReportNotFree_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GameOffer game })
        {
            game.IsReportedNotFree = !game.IsReportedNotFree;
            game.Verification = game.IsReportedNotFree ? VerificationResult.ReportedNotFree : VerificationResult.Unverified;
            game.PriceEvidence = game.IsReportedNotFree ? "Flagged on this computer" : "Manual flag cleared · Recheck with Refresh";
            Remember(game);
            StatusText.Text = game.IsReportedNotFree
                ? "Flagged locally as no longer free; hidden from Discovery."
                : "Not-free flag removed; verify the price on the store before claiming.";
        }
    }
    private async void Refresh_Click(object? sender, RoutedEventArgs e) { _refreshTrigger = "Manual"; await LoadGiveawaysAsync(); }

    private void Navigation_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string section }) NavigateTo(section);
    }

    private void NavigateTo(string section)
    {
        CloseOfferDetails();
        RecordNavigation(currentSection, section);
        currentSection = section;
        UpdateSettingsNavigation();
        UpdateDockNavigation();
        var settingsPage = section == "settings";
        var themesPage = section == "themes";
        var helpPage = section == "help"; var signInPage = section == "signin"; StoreSignInScroll.IsVisible = signInPage;
        DiscoveryScroll.IsVisible = !settingsPage && !themesPage && !helpPage && !signInPage;
        SettingsScroll.IsVisible = settingsPage;
        ThemesScroll.IsVisible = themesPage;
        HelpScroll.IsVisible = helpPage;
        SearchBox.IsEnabled = !settingsPage && !themesPage && !helpPage && !signInPage;
        PageTitle.Text = section switch
        {
            "wishlist" => "My Wishlist", "claimed" => "Claimed Backlog", "valuable" => "Highest Value Games",
            "recent" => "Recently Added", "all" => "All Games", _ => "Discover Free Games"
        };
        PageDescription.Text = PageDescriptionFor(section);
        if (section == "valuable") SortBox.SelectedIndex = 1;
        if (section == "recent") SortBox.SelectedIndex = 0;
        OnPlaySectionShown(section);
        ApplyFilters();
        UpdateSelectedButtons();
    }

    private async void Claim_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameOffer game }) return;
        if (!game.ClaimButtonEnabled)
        {
            StatusText.Text = "Claim link disabled: expired, broken, manually flagged, or store shows it is not a giveaway.";
            return;
        }
        if (!UrlSafety.TryHttps(game.ClaimUrl, out var uri))
        { StatusText.Text = "Unsafe or unsupported claim URL blocked."; return; }
        if (!await ConfirmClaimAsync(uri)) return;
        if (!game.ClaimButtonEnabled || !AllOffers.Contains(game)) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            StatusText.Text = "Check the final store price yourself. Opening a claim page does not mark a game as claimed.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not open claim page: {ex.Message}"; }
    }
    private async Task<bool> ConfirmClaimAsync(Uri uri)
    {
        var dialog = new Window { Title = "Open claim website?", Width = 560, Height = 320,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            RequestedThemeVariant = RequestedThemeVariant };
        var open = new Button { Content = "Open website" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        open.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children =
        {
            new TextBlock { Text = "Destination: " + uri.IdnHost, FontWeight = FontWeight.Bold },
            new TextBox { Text = uri.AbsoluteUri, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 110 },
            new TextBlock { Text = "Check the address and final price. Redirects may lead to another site. Never share passwords with LootDrop.", TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, open } }
        }};
        return await dialog.ShowDialog<bool>(this);
    }

    private void CheapShark_Click(object? sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://www.cheapshark.com/") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { StatusText.Text = $"Could not open CheapShark.com: {ex.Message}"; }
    }

    private void GamerPower_Click(object? sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://www.gamerpower.com/") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { StatusText.Text = $"Could not open GamerPower.com: {ex.Message}"; }
    }
}





