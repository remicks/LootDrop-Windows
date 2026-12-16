using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;
using LootDrop.Views;

internal static class SuggestionChecks
{
    internal static void Run(Action<bool, string> check, string root)
    {
        var original = new LocalLibraryService(Path.Combine(root, "undo-restore"));
        var incoming = new LocalLibraryService(Path.Combine(root, "incoming-restore"));
        SavedGame Saved(int id, string title) => new() { Id = id, Title = title, IsWishlisted = true };
        original.Save(new LibraryState { Games = [Saved(1, "Removed fixture"), Saved(2, "Old title")],
            AppFontKey = "inter", StartInTray = true, NotifyWishlistExpiry = true });
        incoming.Save(new LibraryState { Games = [Saved(2, "New title"), Saved(3, "Added fixture")], AppFontKey = "system",
            CustomThemes = [new CustomThemeRecord { Name = "New palette", Hex = "#424242" }] });
        var recovery = new LibraryTransferService(original);
        var export = new LibraryTransferService(incoming).Export();
        var reviewed = recovery.PreviewExport(export);
        check(reviewed.Summary.Contains("Offers added: 1 (Added fixture)") && reviewed.Summary.Contains("Offers removed: 1 (Removed fixture)") &&
              reviewed.Summary.Contains("Offers changed: 1 (New title)") && reviewed.Summary.Contains("Device preferences: unchanged"),
            "Restore review describes added, removed and changed offers and preserved preferences");
        var applied = recovery.ApplyWithUndo(reviewed);
        check(applied.Undo != null && original.Load().AppFontKey == "inter" && original.Load().NotifyWishlistExpiry &&
              original.Load().Games.Single(g => g.Id == 2).Title == "New title", "Reviewed apply creates safety undo and preserves device preferences");
        var restored = recovery.Undo(applied.Undo!);
        check(restored.Games.Any(g => g.Title == "Removed fixture") && restored.Games.All(g => g.Id != 3) && recovery.Backups().Count >= 2,
            "Undo restores reviewed previous snapshot and backs up the replaced version");
        var second = recovery.ApplyWithUndo(recovery.PreviewExport(export));
        var edited = original.Load();
        edited.AppFontKey = "outfit";
        original.Save(edited);
        bool blocked = false;
        try { recovery.Undo(second.Undo!); } catch (IOException) { blocked = true; }
        check(blocked && original.Load().AppFontKey == "outfit", "Undo refuses to overwrite edits made after restore");

        var now = new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.FromHours(-6));
        GameOffer Offer(int id, DateTime? end, bool cached = false, bool claimed = false, bool wish = true) =>
            new() { Id = id, Title = "Fixture", ExpiresAtUtc = end, IsWishlisted = wish, IsCached = cached, IsClaimed = claimed };
        var soon = Offer(1, now.AddHours(3).UtcDateTime);
        var offers = new[] { soon, soon, Offer(2, now.UtcDateTime), Offer(3, now.AddHours(25).UtcDateTime), Offer(4, null),
            Offer(5, now.AddHours(2).UtcDateTime, cached: true), Offer(6, now.AddHours(2).UtcDateTime, claimed: true),
            Offer(7, now.AddHours(2).UtcDateTime, wish: false), Offer(8, DateTime.SpecifyKind(now.AddHours(2).UtcDateTime, DateTimeKind.Unspecified)) };
        var sent = new Dictionary<string, DateTimeOffset>();
        var due = WishlistReminderPolicy.Due(offers, now, sent, null);
        check(due.Length == 1 && due[0].Expires == now.AddHours(3) && due[0].Id.Length == 64,
            "Wishlist uses timezone-aware future windows, excludes cached/claimed/unknown times, and hashes identifiers");
        sent[due[0].Id] = due[0].Expires;
        check(WishlistReminderPolicy.Due(offers, now.ToUniversalTime(), sent, null).Length == 0 &&
            WishlistReminderPolicy.Due(offers, now, new Dictionary<string, DateTimeOffset>(), now.AddHours(-1)).Length == 0,
            "Persisted expiry IDs dedupe across timezones and cooldown prevents repeat batches");

        int targetCalls = 0, otherCalls = 0;
        bool fail = false;
        var library = new LocalLibraryService(Path.Combine(root, "target-feed"));
        var providers = new FeedProvider[]
        {
            new("GamerPower", _ => { targetCalls++; return fail
                ? Task.FromException<IReadOnlyList<GameOffer>>(new IOException("Fixture offline"))
                : Task.FromResult<IReadOnlyList<GameOffer>>([new GameOffer { Id = 1, Title = "Retry Fixture", SourceName = "GamerPower" }]); }),
            new("Epic Games", _ => { otherCalls++; return Task.FromResult<IReadOnlyList<GameOffer>>([new GameOffer { Id = 2, Title = "Other provider", SourceName = "Epic Games" }]); })
        };
        var window = new MainWindow(library, false, providers);
        window.Show();
        var gameRows = (IEnumerable<GameOffer>)typeof(MainWindow).GetField("AllOffers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        TestSigning.Wait(window.RefreshAsync());
        var retry = typeof(MainWindow).GetMethod("LoadGiveawaysAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        fail = true;
        TestSigning.Wait((Task)retry.Invoke(window, ["GamerPower"])!);
        Dispatcher.UIThread.RunJobs();
        var stale = gameRows.Single(o => o.SourceName == "GamerPower");
        check(targetCalls == 2 && otherCalls == 1 && stale.IsCached && !stale.ClaimButtonEnabled &&
             gameRows.Single(o => o.SourceName == "Epic Games").IsInLiveFeed &&
             window.FindControl<TextBlock>("SourceHealthText")!.Text!.Contains("Last success"),
            "Retry checks one provider, keeps other feeds live, and preserves stale non-claimable data with last success");
        fail = false;
        TestSigning.Wait((Task)retry.Invoke(window, ["GamerPower"])!);
        check(targetCalls == 3 && otherCalls == 1 && !gameRows.Single(o => o.SourceName == "GamerPower").IsCached,
            "Successful per-provider retry replaces stale listing without contacting another feed");
        var reminderSwitch = window.FindControl<CheckBox>("NotifyWishlistExpiryCheck")!;
        check(reminderSwitch.IsChecked == false, "Local wishlist expiry is opt-in");
        reminderSwitch.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        check(library.Load().NotifyWishlistExpiry, "Wishlist expiration opt-in persists without firing any live notification");
        var undoField = typeof(MainWindow).GetField("libraryUndo", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var undoButton = window.FindControl<Button>("UndoLibraryRestoreButton")!;
        var windowRecovery = new LibraryTransferService(library);
        undoField.SetValue(window, windowRecovery.ApplyWithUndo(windowRecovery.PreviewExport(export)).Undo);
        undoButton.IsEnabled = true;
        check(undoField.GetValue(window) != null, "A restore over an existing library offers Undo");
        typeof(MainWindow).GetMethod("SaveLibrary", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
        check(undoField.GetValue(window) == null && !undoButton.IsEnabled &&
              window.FindControl<TextBlock>("LibraryTransferStatus")!.Text!.Contains("Restore backup"),
            "The next library save ends Undo restore, disables its button and points to Restore backup");
        window.AllowExit();
        window.Close();
    }
}
