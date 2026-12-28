using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using LootDrop.Models;
using LootDrop.Services;

namespace LootDrop.Views;

public partial class MainWindow
{
    public Task RefreshAsync() => LoadGiveawaysAsync();
    private void SeedOfflineOffers()
    {
        foreach (var source in FeedCacheService.Sources)
        {
            try
            {
                var snapshot = _cache.Load(source);
                if (snapshot != null)
                {
                    _feedCacheFetched[source] = snapshot.FetchedAtUtc;
                    foreach (var game in FeedCacheService.OfflineOffers(snapshot)) AllOffers.Add(game);
                    _sourceHealth[source] = $"{source}: Cached · Last success {snapshot.FetchedAtUtc.ToLocalTime():g}";
                }
                else _sourceHealth[source] = source + ": Not refreshed · No cache";
            }
            catch { _sourceHealth[source] = source + ": Cache unreadable · Live refresh required"; }
        }
        foreach (var saved in _saved.Values)
        {
            var cached = AllOffers.FirstOrDefault(g => OfferIdentity.Key(g) == OfferIdentity.Key(saved));
            if (cached == null) AllOffers.Add(saved.ToOffer());
            else { cached.IsWishlisted = saved.IsWishlisted; cached.IsClaimed = saved.IsClaimed; cached.IsReportedNotFree = saved.IsReportedNotFree; cached.PlayStatus = saved.PlayStatus; }
        }
        UpdateSourceHealth();
    }
    private readonly Dictionary<string, DateTime> _feedLastSuccess = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _feedCacheFetched = new(StringComparer.Ordinal);
    private readonly HashSet<string> _feedUnavailable = new(StringComparer.Ordinal);

    internal string BuildFeedHealthReport() =>
        "LootDrop feed health (local only)" + Environment.NewLine +
        string.Join(Environment.NewLine, FeedCacheService.Sources.Select(source =>
        {
            var live = AllOffers.Count(g => g.SourceName == source && g.IsInLiveFeed && !g.IsCached);
            var cache = AllOffers.Count(g => g.SourceName == source && g.IsCached);
            DateTime? last = _feedLastSuccess.TryGetValue(source, out var success) ? success :
                _feedCacheFetched.TryGetValue(source, out var fetched) ? fetched : null;
            string status = _feedUnavailable.Contains(source) ? "Refresh failed" :
                _feedLastSuccess.ContainsKey(source) ? "Live refresh succeeded" :
                _feedCacheFetched.ContainsKey(source) ? "Offline cache" : "Not checked or no usable cache";
            return $"{source}: {status}; last successful refresh {last?.ToUniversalTime().ToString("u", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}; live {live}; cached {cache}";
        }));

    private async void CopyFeedHealth_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard is not { } clipboard) { StatusText.Text = "Clipboard unavailable."; return; }
            await clipboard.SetTextAsync(BuildFeedHealthReport());
            StatusText.Text = "Feed health copied. No paths, credentials, or raw errors were included.";
        }
        catch (Exception) { StatusText.Text = "Feed health could not be copied."; }
    }

    private async void RetryFeed_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string source }) await LoadGiveawaysAsync(source);
    }

    private string CachedAge(string source)
    {
        if (_feedLastSuccess.TryGetValue(source, out var last)) return $"Last success {last.ToLocalTime():g}; retry required";
        try { var snapshot = _cache.Load(source); return snapshot == null ? "No cached results" : $"Offline cache from {snapshot.FetchedAtUtc.ToLocalTime():g}"; }
        catch { return "No usable cache"; }
    }
    private void UpdateSourceHealth()
    {
        SourceHealthText.Text = string.Join(Environment.NewLine,
            FeedCacheService.Sources.Select(source => _sourceHealth.TryGetValue(source, out var text) ? text : source + ": Not checked"));
        var warning = _sourceHealth.Values.Any(v => v.Contains("Unavailable") || v.Contains("unreadable") || v.Contains("could not"));
        FeedsButton.Content = warning ? "⚠ Feeds" : "ⓘ Feeds";
        ToolTip.SetTip(FeedsButton, new TextBlock { Text = SourceHealthText.Text + "\nClick to pin or hide provider details.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420 });
        Avalonia.Automation.AutomationProperties.SetHelpText(FeedsButton, SourceHealthText.Text);
        SourceStateText.Text = warning ? "! FEED ISSUE" : _sourceHealth.Values.Any(v => v.Contains(": OK")) ? "● FEEDS READY" :
            _sourceHealth.Values.Any(v => v.Contains(": Cached")) ? "◷ OFFLINE CACHE" : "○ NOT REFRESHED";
    }

    private bool StartLibraryOperation(bool reviewedRecovery = false)
    {
        if (_isLoading || _libraryOperation) { LibraryTransferStatus.Text = "Wait for the current refresh or library operation to finish."; return false; }
        // Finish a pending slider write before taking the reviewed import/export snapshot.
        if (appearanceSaveTimer?.IsEnabled == true || filterSaveTimer?.IsEnabled == true) SaveLibrary();
        if (!reviewedRecovery && LibrarySaveWarning.IsVisible)
        { LibraryTransferStatus.Text = "Library has unsaved changes. Retry saving before exporting or undoing a restore."; return false; }
        _libraryOperation = true;
        CloseOfferDetails();
        _checksCancellation?.Cancel();
        return true;
    }
    private async void ExportLibrary_Click(object? sender, RoutedEventArgs e)
    {
        if (!StartLibraryOperation()) return;
        try
        {
            var bytes = new LibraryTransferService(_library).Export();
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export version 2 collection and named themes", SuggestedFileName = "LootDrop-v2-library.json",
                FileTypeChoices = new[] { new FilePickerFileType("LootDrop library JSON") { Patterns = new[] { "*.json" } } }
            });
            if (file == null) return;
            var destination = file.TryGetLocalPath() ?? throw new IOException("Choose a regular local export file.");
            new LibraryTransferService(_library).WriteExport(destination, bytes);
            LibraryTransferStatus.Text = "Export saved. It contains collection information and links; share it only deliberately.";
        }
        catch (Exception ex) { LibraryTransferStatus.Text = "Export failed: " + ex.Message; }
        finally { _libraryOperation = false; }
    }
    private async void ImportLibrary_Click(object? sender, RoutedEventArgs e)
    {
        if (!StartLibraryOperation(reviewedRecovery: true)) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Review a LootDrop version 2 export", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("LootDrop library JSON") { Patterns = new[] { "*.json" } } }
            });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            var bytes = await SafeHttp.ReadLimitedAsync(input, LibraryTransferService.MaxBytes, CancellationToken.None);
            var transfer = new LibraryTransferService(_library);
            await ReviewImportAsync(transfer, transfer.PreviewExport(bytes));
        }
        catch (Exception ex) { LibraryTransferStatus.Text = "Import was not applied: " + ex.Message; }
        finally { _libraryOperation = false; }
    }
    private async void RestoreBackup_Click(object? sender, RoutedEventArgs e)
    {
        if (!StartLibraryOperation(reviewedRecovery: true)) return;
        try
        {
            var transfer = new LibraryTransferService(_library);
            var backups = transfer.Backups();
            if (backups.Count == 0) { LibraryTransferStatus.Text = "No automatic snapshots yet. The first change to an existing library creates today's snapshot."; return; }
            var dialog = new Window { Title = "Choose a local backup", Width = 620, Height = 270, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant };
            var choices = new ComboBox { ItemsSource = backups.Select(b => $"{b.CreatedUtc.ToLocalTime():g} · {b.Size / 1024.0:F1} KiB · {b.Name}").ToArray(), SelectedIndex = 0,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            var review = new Button { Content = "Review selected backup" };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            review.Click += (_, _) => dialog.Close(choices.SelectedIndex);
            cancel.Click += (_, _) => dialog.Close(-1);
            dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children =
            { new TextBlock { Text = "Choose a snapshot. Nothing is replaced until you approve the next preview.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, choices,
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, review } } } };
            // Nullable result: closing with X must never select backup index zero.
            var selected = await dialog.ShowDialog<int?>(this);
            if (selected is int index && index >= 0 && index < backups.Count)
                await ReviewImportAsync(transfer, transfer.PreviewBackup(backups[index].Name));
        }
        catch (Exception ex) { LibraryTransferStatus.Text = "Restore was not applied: " + ex.Message; }
        finally { _libraryOperation = false; }
    }
    private LibraryRestoreUndo? libraryUndo;

    /// <summary>
    /// Undo swaps back only the exact library a restore wrote, so any later save (a filter click, a refresh, an update check) ends it.
    /// The copy from before the restore stays in Restore backup.
    /// </summary>
    private void LibraryChangedSinceRestore()
    {
        if (libraryUndo == null) return;
        libraryUndo = null;
        UndoLibraryRestoreButton.IsEnabled = false;
        LibraryTransferStatus.Text = "Undo restore is no longer available because the library has changed since. The copy from before the restore is still in Restore backup.";
    }

    private void UndoLibraryRestore_Click(object? sender, RoutedEventArgs e)
    {
        if (libraryUndo is not { } undo || !StartLibraryOperation()) return;
        try
        {
            ApplyRecoveredLibrary(new LibraryTransferService(_library).Undo(undo));
            libraryUndo = null;
            UndoLibraryRestoreButton.IsEnabled = false;
            LibraryTransferStatus.Text = "Restore undone. The replaced copy is still available in Backups.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LibraryTransferStatus.Text = "Undo was not applied. " + ex.Message;
        }
        finally { _libraryOperation = false; }
    }

    private async Task ReviewImportAsync(LibraryTransferService transfer, LibraryImportPreview preview)
    {
        var dialog = new Window { Title = "Review library replacement", Width = 600, Height = 500, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant };
        var apply = new Button { Content = "Replace collection and named themes" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        apply.Click += (_, _) => dialog.Close(true); cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Thickness(22), Spacing = 18, Children =
        { new ScrollViewer { MaxHeight = 350, Content = new TextBlock { Text = (LibrarySaveWarning.IsVisible ? "The current session has unsaved changes. This reviewed replacement uses only the saved data and will discard unsaved collection/theme edits.\n\n" : "") + preview.Summary, TextWrapping = Avalonia.Media.TextWrapping.Wrap } },
            new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, apply } } } };
        if (!await dialog.ShowDialog<bool>(this)) { LibraryTransferStatus.Text = "Cancelled. Your library was not replaced."; return; }
        var result = transfer.ApplyWithUndo(preview);
        ApplyRecoveredLibrary(result.State);
        libraryUndo = result.Undo;
        UndoLibraryRestoreButton.IsEnabled = libraryUndo != null;
        LibraryTransferStatus.Text = libraryUndo == null ? "Collection and named themes restored. Refresh before opening any claim link." : "Collection and named themes restored. Undo restore is available until the library next changes (a filter, a refresh or a setting).";
    }

    private void ApplyRecoveredLibrary(LibraryState state)
    {
        SetSaveFailure(false);
        _saved.Clear();
        foreach (var game in state.Games.Where(g => g.IsWishlisted || g.IsClaimed || g.IsReportedNotFree)) _saved[OfferIdentity.Key(game)] = game;
        customThemes.Clear(); customThemes.AddRange(state.CustomThemes); RefreshSavedThemeList();
        foreach (var game in AllOffers) { game.IsInLiveFeed = false; game.CoverImage?.Dispose(); }
        AllOffers.Clear(); SeedOfflineOffers(); ApplyFilters();

    }
}
