using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;
using LootDrop.Views;

internal static class EpicFeedWindowChecks
{
    public static void Run(Action<bool,string> check, string root)
    {
        var dir = Path.Combine(root, "epic-feed-window-" + Guid.NewGuid().ToString("N"));
        var library = new LocalLibraryService(dir);
        var cache = new FeedCacheService(dir);
        var prior = AdditionalGiveawayService.ParseEpicGiveaways(EpicFeedParserChecks.Batch(
            EpicFeedParserChecks.Candidate("cached-epic"))).Single();
        cache.Save("Epic Games", [prior]);
        var cachedBytes = File.ReadAllBytes(Path.Combine(dir, "FeedCache", "EpicGames.json"));
        var saved = SavedGame.FromOffer(prior);
        saved.IsClaimed = true;
        saved.IsWishlisted = true;
        library.Save(new LibraryState { Games = [saved] });

        var payload = EpicFeedParserChecks.Batch(EpicFeedParserChecks.MalformedPrice());
        var healthyCalls = 0;
        var window = new MainWindow(library, false, [
            new FeedProvider("Epic Games", _ => Task.FromResult(AdditionalGiveawayService.ParseEpicGiveaways(payload))),
            new FeedProvider("GamerPower", _ =>
            {
                healthyCalls++;
                return Task.FromResult<IReadOnlyList<GameOffer>>([new GameOffer
                { Id = 81, Title = "Other healthy provider", SourceName = "GamerPower" }]);
            })
        ]);
        window.Show();
        try
        {
            var rows = (IEnumerable<GameOffer>)typeof(MainWindow).GetField("AllOffers",
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var retry = typeof(MainWindow).GetMethod("LoadGiveawaysAsync",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            string Health() => window.FindControl<TextBlock>("SourceHealthText")!.Text!;
            void Refresh()
            {
                TestSigning.Wait(window.RefreshAsync());
                Dispatcher.UIThread.RunJobs();
            }
            void Retry()
            {
                TestSigning.Wait((Task)retry.Invoke(window, ["Epic Games"])!);
                Dispatcher.UIThread.RunJobs();
            }

            Refresh();
            check(rows.Any(g => g.SourceName == "Epic Games" && g.IsCached && !g.ClaimButtonEnabled) &&
                File.ReadAllBytes(Path.Combine(dir, "FeedCache", "EpicGames.json")).SequenceEqual(cachedBytes) &&
                Health().Contains("Epic Games: Unavailable") && Health().Contains("GamerPower: OK"),
                "Epic malformed full refresh retains old cache byte-for-byte, marks stale and preserves healthy provider");
            check(library.Load().Games.Single(g => g.SourceName == "Epic Games").IsClaimed &&
                library.Load().Games.Single(g => g.SourceName == "Epic Games").IsWishlisted,
                "Epic malformed refresh preserves the user's claimed and wishlist flags");

            var good = EpicFeedParserChecks.Candidate("new-epic");
            payload = EpicFeedParserChecks.Batch(good, EpicFeedParserChecks.MalformedDate());
            Retry();
            check(!rows.Any(g => g.ProviderId == "new-epic") &&
                rows.Any(g => g.SourceName == "Epic Games" && g.IsCached) && healthyCalls == 1 &&
                File.ReadAllBytes(Path.Combine(dir, "FeedCache", "EpicGames.json")).SequenceEqual(cachedBytes),
                "Mixed invalid Epic targeted retry leaves prior cache intact and does not fetch another provider");

            payload = EpicFeedParserChecks.Batch(good);
            Retry();
            check(rows.Any(g => g.ProviderId == "new-epic" && g.IsInLiveFeed && !g.IsCached) &&
                cache.Load("Epic Games")!.Games.Single().ProviderId == "new-epic" &&
                Health().Contains("Epic Games: OK") && healthyCalls == 1,
                "Successful Epic retry replaces stale cache with healthy live results");

            var goodBytes = File.ReadAllBytes(Path.Combine(dir, "FeedCache", "EpicGames.json"));
            payload = EpicFeedParserChecks.Batch(EpicFeedParserChecks.MalformedDate());
            Retry();
            check(rows.Any(g => g.ProviderId == "new-epic" && g.IsCached && !g.ClaimButtonEnabled) &&
                File.ReadAllBytes(Path.Combine(dir, "FeedCache", "EpicGames.json")).SequenceEqual(goodBytes),
                "Malformed Epic retry turns prior live result into a disabled stale offer without rewriting cache");

            payload = EpicFeedParserChecks.Batch(EpicFeedParserChecks.Candidate(discounted: 1000));
            Retry();
            check(cache.Load("Epic Games")!.Games.Count == 0 &&
                !rows.Any(g => g.SourceName == "Epic Games" && g.IsCached) &&
                Health().Contains("Epic Games: OK") && healthyCalls == 1,
                "Legitimate ineligible Epic response retires old cache rather than showing feed failure");

            payload = EpicFeedParserChecks.Batch(EpicFeedParserChecks.Candidate("another"));
            Retry();
            check(rows.Any(g => g.ProviderId == "another" && g.SourceName == "Epic Games" &&
                g.IsInLiveFeed && !g.IsCached) &&
                cache.Load("Epic Games")!.Games.Single().ProviderId == "another" &&
                Health().Contains("Epic Games: OK") && healthyCalls == 1,
                "Pre-empty Epic retry populated a healthy live listing and persisted cache");
            payload = EpicFeedParserChecks.Batch();
            Refresh();
            check(cache.Load("Epic Games")!.Games.Count == 0 &&
                !rows.Any(g => g.SourceName == "Epic Games" && (g.IsCached || g.IsInLiveFeed)) &&
                Health().Contains("Epic Games: OK") && healthyCalls == 2 &&
                library.Load().Games.Single(g => g.SourceName == "Epic Games").ProviderId == prior.ProviderId,
                "Actual empty Epic catalog retires listings on full refresh without erasing saved library history");
        }
        finally { window.AllowExit(); window.Close(); }
    }
}
