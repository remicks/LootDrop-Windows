using LootDrop.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LootDrop.Services;

// JSON stored under %LOCALAPPDATA%\LootDrop, separate from the app installation folder.
public sealed class LocalLibraryService
{
    private readonly string _path;
    private bool _loadFailed;
    /// <summary>Today's daily snapshot as it was when this service last checked it; see <see cref="DailyBackupChecked"/>.</summary>
    private (string? Path, DateTime WrittenUtc, long Length) _checkedDaily;
    private const int MaxLibraryBytes = 8 * 1024 * 1024;
    public string DataDirectory => Path.GetDirectoryName(_path)!;

    public LocalLibraryService(string? dataDirectory = null)
    {
        _path = Path.Combine(dataDirectory ?? AppPaths.DataRoot, "library.json");
    }

    /// <summary>True once a library file has been saved; a missing file means this is a first launch.</summary>
    public bool HasSavedLibrary => File.Exists(_path);

    private void CheckPaths()
    {
        foreach (var path in new[] { Path.GetDirectoryName(_path)!, _path })
            if ((File.Exists(path) || Directory.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Library links are not supported.");
    }

    public LibraryState Load()
    {
        try
        {
            CheckPaths();
            if (!File.Exists(_path)) return new LibraryState();
            return LibraryTransferService.Parse(SafeLocalFiles.Read(_path, MaxLibraryBytes));
        }
        catch { _loadFailed = true; throw; }
    }

    public static void Validate(LibraryState state)
    {
            if (state.Schema != 1)
                throw new InvalidDataException("Unsupported library schema.");
            if (state.DesktopDockWidth is not (360 or 400 or 480 or 560) ||
                state.DesktopDockMonitor == null || state.DesktopDockMonitor.Length > 32 ||
                state.DesktopDockMonitor.Any(char.IsControl))
                throw new InvalidDataException("Unsupported desktop docking preferences.");
            if (state.WishlistReminderHistory == null || state.WishlistReminderHistory.Count > 10000 ||
                state.WishlistReminderHistory.Any(pair => pair.Key.Length != 64 || !pair.Key.All(char.IsAsciiHexDigit)))
                throw new InvalidDataException("Invalid wishlist reminder history.");
            if (!FontCatalog.IsValid(state.AppFontKey)) throw new InvalidDataException("Unsupported embedded font choice.");
            if (!AppIconCatalog.IsValid(state.AppIconKey)) throw new InvalidDataException("Unsupported app icon choice.");
            if (state.SelectedPlatforms == null || state.SelectedStores == null ||
                state.SelectedPlatforms.Count > 32 || state.SelectedStores.Count > 32 ||
                state.SelectedPlatforms.Any(s => s == null || s.Length > 128) ||
                state.SelectedStores.Any(s => s == null || s.Length > 128) ||
                state.SelectedPlatform == null || state.SelectedPlatform.Length > 128 ||
                state.SelectedStore == null || state.SelectedStore.Length > 128)
                throw new InvalidDataException("Library contains unsupported filter settings.");
            if (state.FilterPresets == null || state.FilterPresets.Count > 24 ||
                state.FilterPresets.Any(p => p == null || !FilterPreset.ValidName(p.Name) ||
                    p.Platforms == null || p.Stores == null || p.Platforms.Count > 5 || p.Stores.Count > 8 ||
                    p.Platforms.Any(x => !FilterPreset.KnownPlatform(x)) ||
                    p.Stores.Any(x => !FilterPreset.KnownStore(x)) ||
                    p.SortIndex is < 0 or > 3) ||
                state.FilterPresets.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.FilterPresets.Count)
                throw new InvalidDataException("Library contains invalid filter presets.");
            if (state.Games == null || state.Games.Count > 10000 ||
                state.Games.Any(g => g == null || g.Title == null || g.Description == null ||
                    g.Platforms == null || g.ClaimUrl == null || g.ImageUrl == null || g.SourceName == null ||
                    g.Title.Length > 4096 || g.Description.Length > 65536 || g.Platforms.Length > 4096 ||
                    g.OriginalValue < 0 || g.OriginalValue > 1_000_000m ||
                    g.ClaimUrl.Length > 4096 || g.ImageUrl.Length > 4096 || g.SourceName.Length > 128 ||
                    g.ProviderId == null || g.ProviderId.Length > 2048 || (g.PlayStatus != null && g.PlayStatus.Length > 32)) ||
                (state.UpdatingFrom?.Length ?? 0) > 32 || (state.UpdatingTo?.Length ?? 0) > 32 ||
                state.ThemeName == null || state.ThemeName.Length > 64 || !IsHex(state.CustomAccentHex) ||
                state.CustomThemeBasePreset == null || state.CustomThemeBasePreset.Length > 64 ||
                state.ThemeBackgroundPath == null || state.ThemeBackgroundPath.Length > 4096 ||
                state.CustomThemes == null || state.CustomThemes.Count > 256 ||
                state.CustomThemes.Any(t => t == null || string.IsNullOrWhiteSpace(t.Name) || t.Name.Length > 45 ||
                    !IsHex(t.Hex) || t.BackgroundPath == null || t.BackgroundPath.Length > 4096 ||
                    t.BasePreset == null || t.BasePreset.Length > 64))
                throw new InvalidDataException("Library contains unsupported data.");
            if (state.Games.Select(OfferIdentity.Key).Distinct().Count() != state.Games.Count)
                throw new InvalidDataException("Duplicate provider offer identities in library.");
    }

    private static bool IsHex(string? hex) => hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(char.IsAsciiHexDigit);

    public void Save(LibraryState state)
    {
        if (_loadFailed) throw new IOException("Saving disabled to preserve the unreadable library. Back it up and repair it before restarting.");
        Validate(state);
        CheckPaths();
        // Validate the current primary every time; skip only redundant daily snapshot verification.
        // Retain compatible unknown local fields from a readable existing library, not incoming imports.
        if (File.Exists(_path))
        {
            // Never overwrite a malformed primary, even if today's backup has already been checked.
            var existing = SafeLocalFiles.Read(_path, MaxLibraryBytes);
            state.CompatibleFields = LibraryTransferService.Parse(existing).CompatibleFields;
            if (!DailyBackupChecked())
            {
                new LibraryTransferService(this).DailyBackup(existing);
                RememberDailyBackup();
            }
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > MaxLibraryBytes) throw new IOException("Library exceeds 8 MiB.");
        LibraryTransferService.Parse(bytes); // Never commit a serialization the strict reader cannot reload.
        var folder = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(folder);
        var tempPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(flushToDisk: true); }
            CheckPaths();
            File.Move(tempPath, _path, true);
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    private bool DailyBackupChecked()
    {
        var path = LibraryTransferService.DailyBackupPath(DataDirectory, DateTime.UtcNow);
        if (_checkedDaily.Path != path) return false;
        var info = new FileInfo(path);
        return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0 &&
            info.LastWriteTimeUtc == _checkedDaily.WrittenUtc && info.Length == _checkedDaily.Length;
    }

    private void RememberDailyBackup()
    {
        var path = LibraryTransferService.DailyBackupPath(DataDirectory, DateTime.UtcNow);
        var info = new FileInfo(path);
        _checkedDaily = info.Exists ? (path, info.LastWriteTimeUtc, info.Length) : default;
    }

    internal byte[] ReplaceReviewed(LibraryState state)
    {
        Validate(state); CheckPaths();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > MaxLibraryBytes) throw new IOException("Library exceeds 8 MiB.");
        LibraryTransferService.Parse(bytes);
        SafeLocalFiles.WriteAtomic(_path, bytes);
        _loadFailed = false;
        return bytes;
    }
}

public sealed class LibraryState
{
    public int Schema { get; set; } = 1;
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? CompatibleFields { get; set; }
    public List<SavedGame> Games { get; set; } = new();
    // Legacy single-platform setting is kept to read older library.json files.
    public string SelectedPlatform { get; set; } = "All";
    public List<string> SelectedPlatforms { get; set; } = new();
    public List<FilterPreset> FilterPresets { get; set; } = new();
    public bool RememberFiltersOnLaunch { get; set; } = false;
    public string SelectedStore { get; set; } = "All";
    public int SortIndex { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; } = false;
    // Written for older copies and the checks only: whether LootDrop starts with Windows is always read from the Run key.
    public bool StartWithWindows { get; set; } = false;
    public bool StartInTray { get; set; }
    public List<string> SelectedStores { get; set; } = new();
    public string AppFontKey { get; set; } = "outfit";
    public string AppIconKey { get; set; } = "theme";
    public string ThemeName { get; set; } = "Purple";
    public string ThemeMode { get; set; } = "Preferred";
    public string CustomAccentHex { get; set; } = "#A448F4";
    public string CustomThemeBasePreset { get; set; } = "Purple";
    public List<CustomThemeRecord> CustomThemes { get; set; } = new();
    public string ThemeBackgroundPath { get; set; } = "";
    public bool SidebarCollapsed { get; set; } = false;
    public bool SidebarRight { get; set; } = false;
    // Device-only preferences; imports never enable or change desktop docking.
    public bool DesktopDockEnabled { get; set; } = false;
    public bool DesktopDockRight { get; set; } = true;
    public string DesktopDockMonitor { get; set; } = "";
    public int DesktopDockWidth { get; set; } = 400;
    // Device-only window and navigation preferences (0.7.16). Unreadable values fall back to
    // defaults when applied instead of rejecting the library.
    public double NavigationWidth { get; set; } = 220;
    public bool RememberWindow { get; set; } = true;
    public bool ShowTaskbarButton { get; set; } = true;
    public bool ConfirmExit { get; set; } = false;
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowPixelWidth { get; set; }
    public int WindowPixelHeight { get; set; }
    public bool WindowMaximized { get; set; }
    // 0.8.0 device preferences. Out-of-range values fall back to defaults when applied.
    public int AutoRefreshMinutes { get; set; } = 20;
    public bool AutoRefreshPaused { get; set; }
    public bool NotifyNewOffers { get; set; } = true;
    public bool NotifyWishlistExpiry { get; set; }
    public DateTimeOffset? LastWishlistReminderUtc { get; set; }
    public Dictionary<string, DateTimeOffset> WishlistReminderHistory { get; set; } = new(StringComparer.Ordinal);
    public string ShowHotkey { get; set; } = "Ctrl+Alt+D";
    // Null in libraries saved before 0.8.0 (setup is then treated as done). False means "Later".
    public bool? SetupCompleted { get; set; }
    // 0.8.1 options.
    public bool LookupGameInfo { get; set; } = true;
    public bool HideClaimedInDiscover { get; set; }
    // 0.8.2 option: read Steam, Epic, GOG Galaxy and Ubisoft Connect install lists.
    public bool DetectInstalledGames { get; set; } = true;
    // 0.8.3 update options. Since 1.0.0 is a stable release, tester prereleases are opt-in.
    public bool IncludePrereleases { get; set; } = false;
    // 0 (or missing) in libraries saved while tester prereleases were the default: their IncludePrereleases = true may be that
    // old default rather than a choice, so LootDrop moves them to stable releases once (MainWindow.MoveToStableChannel).
    // 1 means the saved channel is the user's own choice and is kept.
    public int UpdateChannelVersion { get; set; }
    public bool CheckUpdatesAutomatically { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string UpdatingFrom { get; set; } = "";
    public string UpdatingTo { get; set; } = "";
    public int WindowOpacityPercent { get; set; } = 100;
    public int WallpaperDimPercent { get; set; } = 72;
    public bool LowGraphicsMode { get; set; } = false;
    public bool ForceSoftwareRendering { get; set; } = false;
    // Legacy About fields retained only for compatibility with existing library.json files.
    // About credits are no longer editable through the app and these values are ignored.
    public string AboutTesters { get; set; } = "";
    public string AboutContributors { get; set; } = "";
    public string AboutDiscordUrl { get; set; } = "";
    public string AboutSocialOneUrl { get; set; } = "";
    public string AboutSocialTwoUrl { get; set; } = "";
    public bool HideUnverified { get; set; }
}

public sealed class CustomThemeRecord
{
    public string Name { get; set; } = "";
    public string Hex { get; set; } = "#A448F4";
    public string BackgroundPath { get; set; } = "";
    public string BasePreset { get; set; } = "Purple";
}

public sealed class SavedGame
{
    public DateTime? LastFetchedUtc { get; set; }
    public string SourceName { get; set; } = "GamerPower";
    public int Id { get; set; }
    public string ProviderId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Platforms { get; set; } = "";
    public string Worth { get; set; } = "";
    public decimal OriginalValue { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime PublishedAtUtc { get; set; }
    public string ImageUrl { get; set; } = "";
    public string ClaimUrl { get; set; } = "";
    public string GamerPowerUrl { get; set; } = "";
    public int Users { get; set; }
    public bool IsWishlisted { get; set; }
    public bool IsClaimed { get; set; }
    public bool IsReportedNotFree { get; set; }
    // 0.8.2: your own play status for a claimed game: "", "Playing" or "Finished".
    public string PlayStatus { get; set; } = "";

    public static SavedGame FromOffer(GameOffer offer) => new()
    {
        LastFetchedUtc = offer.LastFetchedUtc,
        SourceName = offer.SourceName, Id = offer.Id, ProviderId = offer.ProviderId, Title = offer.Title, Description = offer.Description,
        Platforms = offer.Platforms, Worth = offer.Worth, OriginalValue = offer.OriginalValue,
        ExpiresAtUtc = offer.ExpiresAtUtc, PublishedAtUtc = offer.PublishedAtUtc,
        ImageUrl = offer.ImageUrl, ClaimUrl = offer.ClaimUrl,
        GamerPowerUrl = offer.GamerPowerUrl, Users = offer.Users,
        IsWishlisted = offer.IsWishlisted, IsClaimed = offer.IsClaimed,
        IsReportedNotFree = offer.IsReportedNotFree, PlayStatus = offer.PlayStatus
    };

    public GameOffer ToOffer(bool cached = false, string? note = null) => new()
    {
        LastFetchedUtc = LastFetchedUtc,
        SourceName = SourceName, Id = Id, ProviderId = ProviderId, Title = Title, Description = Description,
        Platforms = Platforms, Worth = Worth, OriginalValue = OriginalValue,
        ExpiresAtUtc = ExpiresAtUtc, PublishedAtUtc = PublishedAtUtc,
        ImageUrl = ImageUrl, ClaimUrl = ClaimUrl, GamerPowerUrl = GamerPowerUrl,
        Users = Users, IsWishlisted = IsWishlisted, IsClaimed = IsClaimed,
        IsReportedNotFree = IsReportedNotFree, PlayStatus = GameOffer.NormalizePlayStatus(PlayStatus),
        IsInLiveFeed = false,
        IsCached = cached,
        AvailabilityNote = note ?? "Not in current live feed — saved for your records",
        PriceEvidence = cached ? "Cached listing · Price unverified · Refresh before opening" : "Saved record · Refresh before opening"
    };
}

