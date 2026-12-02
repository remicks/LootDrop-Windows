using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;
using LootDrop.Views;
using System.Collections.ObjectModel;
using System.Reflection;

// 0.8.2: installed-game detection, Play hand-off to launchers, play status and Pick something to play.
internal static class FeatureChecks082
{
    static string Acf(string id, string name, int flags) => "\"AppState\"\n{\n\t\"appid\"\t\t\"" + id + "\"\n\t\"name\"\t\t\"" + name + "\"\n\t\"StateFlags\"\t\t\"" + flags + "\"\n}\n";
    static string Item(string name, string app, string ns, string item, string main = "", bool incomplete = false) =>
        System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["DisplayName"] = name, ["AppName"] = app, ["CatalogNamespace"] = ns, ["CatalogItemId"] = item, ["MainGameAppName"] = main, ["bIsIncompleteInstall"] = incomplete });

    public static LauncherSources Fixture(string root)
    {
        var steam = Path.Combine(root, "Steam"); var second = Path.Combine(root, "SteamLibrary2"); var epic = Path.Combine(root, "EpicManifests");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps")); Directory.CreateDirectory(Path.Combine(second, "steamapps")); Directory.CreateDirectory(epic);
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + steam.Replace("\\", "\\\\") + "\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + second.Replace("\\", "\\\\") + "\"\n\t}\n}\n");
        File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_1607680.acf"), Acf("1607680", "Bread & Fred", 4));
        File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_999.acf"), Acf("999", "Half Downloaded", 1026 & ~4));
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_700.acf"), Acf("700", "Second Drive Game", 6));
        File.WriteAllText(Path.Combine(epic, "a.item"), Item("Contractor: The Clean Up Part 2", "CleanUp2", "ns1", "item1"));
        File.WriteAllText(Path.Combine(epic, "b.item"), Item("Contractor DLC", "CleanUpDlc", "ns1", "item2", main: "CleanUp2"));
        File.WriteAllText(Path.Combine(epic, "c.item"), Item("Broken Install", "Broken", "ns2", "item3", incomplete: true));
        File.WriteAllText(Path.Combine(epic, "d.item"), Item("Evil", "x\" & calc", "ns3", "item4"));
        File.WriteAllText(Path.Combine(epic, "e.item"), "{not json");
        return new LauncherSources(steam, epic, new[] { ("1173089864", "Maneater", ""), ("1807870657", "Maneater: Truth Quest", "1173089864") }, new[] { ("5487", "D:/Ubisoft/RidersRepublic/"), ("x1", "D:/Bad/") });
    }

    public static void RunCore(Action<bool,string> check, string root)
    {
        check(LauncherLibrary.SteamGame(Acf("570", "Dota 2", 4))?.PlayUri.OriginalString == "steam://rungameid/570" && LauncherLibrary.SteamGame(Acf("570", "Dota 2", 2)) == null && LauncherLibrary.SteamGame(Acf("57a", "Bad", 4)) == null, "Steam games count only when fully installed and with a numeric app ID");
        check(LauncherLibrary.LibraryPaths("\"path\"\t\t\"D:\\\\Games\\\\Steam\"").SequenceEqual(new[] { @"D:\Games\Steam" }), "Steam library folders are read from libraryfolders.vdf");
        var epic = LauncherLibrary.EpicGame(Item("Fortnite", "Fortnite", "fn", "4fe75bbc"));
        check(epic?.PlayUri.OriginalString == "com.epicgames.launcher://apps/fn%3A4fe75bbc%3AFortnite?action=launch&silent=true", "Epic games launch through Epic's own apps link");
        check(LauncherLibrary.EpicGame(Item("DLC", "d", "n", "i", main: "base")) == null && LauncherLibrary.EpicGame(Item("Half", "h", "n", "i", incomplete: true)) == null && LauncherLibrary.EpicGame(Item("Evil", "x\" & calc", "n", "i")) == null && LauncherLibrary.EpicGame("{bad") == null, "Epic DLC, incomplete installs, unsafe IDs and broken manifests are skipped");
        check(LauncherLibrary.Gog("1173089864", "Maneater")?.PlayUri.OriginalString == "goggalaxy://openGameView/1173089864" && LauncherLibrary.Gog("abc", "x") == null, "GOG games open in GOG Galaxy by numeric ID only");
        check(LauncherLibrary.Ubisoft("5487", "D:/Ubisoft/RidersRepublic/")?.Name == "RidersRepublic" && LauncherLibrary.Ubisoft("5487", "D:/Ubisoft/RidersRepublic/")!.PlayUri.OriginalString == "uplay://launch/5487/0" && LauncherLibrary.Ubisoft("../5", "D:/x") == null, "Ubisoft Connect games use the install folder name and a numeric launch ID");

        var found = LauncherLibrary.Scan(Fixture(Path.Combine(root, "launchers")));
        check(found.Select(g => g.Name).OrderBy(n => n).SequenceEqual(new[] { "Bread & Fred", "Contractor: The Clean Up Part 2", "Maneater", "RidersRepublic", "Second Drive Game" }), "A scan finds installed games across Steam libraries, Epic, GOG and Ubisoft, skipping DLC and partial installs");
        check(LauncherLibrary.Scan(new LauncherSources(Path.Combine(root, "missing"), Path.Combine(root, "missing2"), Array.Empty<(string, string, string)>(), Array.Empty<(string, string)>())).Count == 0, "Missing launchers simply find nothing");
        check(found.All(g => LauncherLibrary.IsLaunchUri(g.PlayUri)), "Every detected game has an allowed launcher link");
        check(!LauncherLibrary.IsLaunchUri(new Uri("file:///C:/Windows/calc.exe")) && !LauncherLibrary.IsLaunchUri(new Uri("https://example.org/")) && !LauncherLibrary.IsLaunchUri(new Uri("steam://run/1&calc")) && LauncherLibrary.IsLaunchUri(new Uri("steam://install/570")), "Only Steam, Epic, GOG Galaxy and Ubisoft links can be started");

        check(LauncherLibrary.Match(found, "Bread and Fred (Epic Games) Giveaway", "https://store.epicgames.com/p/bread", "Epic Games")?.Launcher == "Steam", "A claimed game matches its installed copy by exact name, whichever launcher has it");
        check(LauncherLibrary.Match(found, "Riders Republic (Ubisoft) Giveaway", "", "Ubisoft")?.Id == "5487", "Spacing differences don't stop a match");
        check(LauncherLibrary.Match(found, "Anything", "https://store.steampowered.com/app/700/", "Steam")?.Name == "Second Drive Game" && LauncherLibrary.Match(found, "Bread & Fred", "https://store.steampowered.com/app/12345/", "Steam") == null, "A Steam claim link matches by app ID only, never by name");
        check(LauncherLibrary.Match(found, "Bread", "", "") == null && LauncherLibrary.Match(found, "", "", "") == null, "Partial names never match");
        var twice = found.Append(new InstalledGame("GOG Galaxy", "Bread & Fred", "1", new Uri("goggalaxy://openGameView/1"))).ToList();
        check(LauncherLibrary.Match(twice, "Bread & Fred", "https://www.gog.com/game/bread", "GOG")?.Launcher == "GOG Galaxy", "When two launchers have the game, the offer's own store wins");
        check(LauncherLibrary.SteamInstallUri("https://store.steampowered.com/app/570/")?.OriginalString == "steam://install/570" && LauncherLibrary.SteamInstallUri("https://store.epicgames.com/p/x") == null, "Install in Steam is offered only with a real Steam app link");

        check(GameOffer.NormalizePlayStatus("Finished") == "Finished" && GameOffer.NormalizePlayStatus("Hacked") == "" && GameOffer.NormalizePlayStatus(null) == "", "Unknown play statuses read as not started");
        var saved = SavedGame.FromOffer(new GameOffer { Id = 5, Title = "T", IsClaimed = true, PlayStatus = "Playing" });
        check(saved.PlayStatus == "Playing" && saved.ToOffer().PlayStatus == "Playing" && new SavedGame { PlayStatus = "weird" }.ToOffer().PlayStatus == "", "Play status is saved with the collection and cleaned when read");
        var state = new LibraryState { Games = new() { new SavedGame { Title = "x", PlayStatus = new string('a', 33) } } };
        var threw = false; try { LocalLibraryService.Validate(state); } catch (InvalidDataException) { threw = true; }
        check(threw && new LibraryState().DetectInstalledGames, "Oversized play statuses are rejected and detection is on by default");
        var offer = new GameOffer { Title = "x", IsClaimed = true, Installed = found[0] };
        check(offer.ShowPlayRow && offer.CanPlay && offer.PlayButtonText == "▶ Play" && offer.InstallBadge.StartsWith("Installed · Steam") && !new GameOffer { Title = "x", Installed = found[0] }.ShowPlayRow, "Only claimed games show the Installed row and Play");
    }

    public static void RunWindow(Action<bool,string> check, string root, bool screenshots)
    {
        var library = new LocalLibraryService(Path.Combine(root, "features-082"));
        library.Save(new LibraryState { Games = new() {
            new SavedGame { Id = 821, Title = "Bread and Fred (Epic Games) Giveaway", IsClaimed = true, Platforms = "PC", ClaimUrl = "https://store.epicgames.com/p/bread" },
            new SavedGame { Id = 822, Title = "Not Installed Here", IsClaimed = true, Platforms = "PC", ClaimUrl = "https://store.steampowered.com/app/4242/" },
            new SavedGame { Id = 823, Title = "Finished Game", IsClaimed = true, PlayStatus = "Finished", Platforms = "PC", ClaimUrl = "https://store.epicgames.com/p/done" },
            new SavedGame { Id = 824, Title = "Maneater", IsWishlisted = true, Platforms = "PC", ClaimUrl = "https://www.gog.com/game/maneater" } } });
        var window = new MainWindow(library, false); window.Show();
        void Settle() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        object? Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
        Settle();
        var offers = Field<ObservableCollection<GameOffer>>("AllOffers");
        GameOffer Game(int id) => offers.Single(o => o.Id == id);

        Invoke("NavigateTo", "claimed"); Settle();
        check(window.InstalledGames.Count == 0 && Game(821).Installed == null, "The checks window never reads this PC's launchers");
        check(window.FindControl<Button>("PickGameButton")!.IsVisible && !window.FindControl<CheckBox>("HideClaimedCheck")!.IsVisible, "Claimed Backlog shows Pick something to play instead of Hide claimed");

        typeof(MainWindow).GetField("_launcherSources", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, (Func<LauncherSources>)(() => Fixture(Path.Combine(root, "launchers-window"))));
        ((Task)Invoke("ScanInstalledGamesAsync")!).GetAwaiter().GetResult(); Settle();
        check(Game(821).IsInstalled && Game(821).Installed!.Launcher == "Steam" && !Game(822).IsInstalled && Game(824).Installed == null, "Claimed games are matched to installed copies; wishlist-only games aren't");
        check(Game(822).ShowPlayRow && Game(822).PlayButtonText == "Install in Steam", "A claimed Steam game that isn't installed offers Steam's install dialog");

        Invoke("Play_Click", new Button { Tag = Game(821) }, new RoutedEventArgs()); Settle();
        check(window.LastLaunchUri?.OriginalString == "steam://rungameid/1607680" && Game(821).PlayStatus == "Playing" && library.Load().Games.Single(g => g.Id == 821).PlayStatus == "Playing", "Play hands off to the launcher (recorded only in checks) and marks the game Playing");
        Invoke("Play_Click", new Button { Tag = Game(822) }, new RoutedEventArgs()); Settle();
        check(window.LastLaunchUri?.OriginalString == "steam://install/4242" && Game(822).PlayStatus == "", "Install in Steam opens the install dialog without changing play status");

        Invoke("Details_Click", new Button { Tag = Game(821) }, new RoutedEventArgs()); Settle();
        var box = window.FindControl<ComboBox>("PlayStatusBox")!;
        check(box.SelectedIndex == 1 && window.FindControl<StackPanel>("DetailsPlayPanel")!.IsVisible, "Details shows the play status for claimed games");
        box.SelectedIndex = 2; Settle();
        check(Game(821).PlayStatus == "Finished" && library.Load().Games.Single(g => g.Id == 821).PlayStatus == "Finished", "Changing the play status in Details is saved");
        if (screenshots) { using var frame = window.CaptureRenderedFrame(); frame!.Save(Path.Combine(AppContext.BaseDirectory, "theme-screenshots", "Play-0.8.2.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        Invoke("CloseOfferDetails"); Settle();

        Invoke("PickGame_Click", window.FindControl<Button>("PickGameButton"), new RoutedEventArgs()); Settle();
        var picked = window.FindControl<Grid>("OfferDetailsOverlay")!.DataContext as GameOffer;
        check(picked?.Id == 822, "Pick something to play skips finished games");
        Invoke("CloseOfferDetails"); Settle();
        Game(822).PlayStatus = "Finished";
        Invoke("PickGame_Click", window.FindControl<Button>("PickGameButton"), new RoutedEventArgs()); Settle();
        check(!window.FindControl<Grid>("OfferDetailsOverlay")!.IsVisible && (window.FindControl<TextBlock>("StatusText")!.Text ?? "").StartsWith("Nothing to pick"), "With everything finished, Pick says so instead of opening a game");

        Invoke("NavigateTo", "settings"); Settle();
        window.FindControl<CheckBox>("DetectInstalledGamesCheck")!.IsChecked = false; Settle();
        check(!library.Load().DetectInstalledGames && window.InstalledGames.Count == 0 && !Game(821).IsInstalled, "Turning detection off is saved and clears Installed");
        window.AllowExit(); window.Close(); Settle();
    }
}
