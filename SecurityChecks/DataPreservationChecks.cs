using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;
using LootDrop.Views;

internal static class DataPreservationChecks
{
    public static void Run(Action<bool,string> check, string root)
    {
        Directory.CreateDirectory(root);
        var dir = Path.Combine(root, "managed");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "library.json");
        void Reject(Action action, string name)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            { check(true, name); return; }
            throw new Exception("Accepted invalid fixture: " + name);
        }
        var transfer = new LibraryTransferService(new LocalLibraryService(dir));
        foreach (var bad in new[] { "{}", "{\"IncludePrereleases\":true,\"CheckUpdatesAutomatically\":true}", "{\"Wrong\":1}", "{\"Games\":null}", "{\"Games\":[],\"Schema\":2}",
            "{\"Games\":[],\"Games\":[]}", "{\"Games\":[],\"games\":[]}", "{\"Games\":[],\"sortIndex\":2}",
            "{\"Games\":[],\"Format\":\"foreign\"}", "{\"Format\":\"LootDrop-Version2-Library\",\"Schema\":1,\"Library\":{\"Games\":[]}}",
            "{\"Games\":[{\"Id\":12},{\"Id\":12}]}" })
        {
            File.WriteAllText(path,bad);
            var broken = new LocalLibraryService(dir);
            Reject(() => broken.Load(), "Primary rejects malformed root or identity");
            Reject(() => broken.Save(new LibraryState()), "Autosave blocked after invalid load");
            check(File.ReadAllText(path)==bad,"Invalid primary preserved byte-for-byte");
        }
        File.WriteAllText(path, "{\"Games\":[],\"CompatibleFixture\":{\"local\":true}}");
        var library = new LocalLibraryService(dir);
        check(library.Load().Games.Count == 0, "Explicit legacy empty Games is readable");
        library.Save(new LibraryState { Games = new(){ new SavedGame { Id=51, Title="Valid", IsClaimed=true, ClaimUrl="https://independent-store.com/game" } } });
        transfer = new LibraryTransferService(library);
        var bytes=transfer.Export();
        check(library.Load().CompatibleFields!.ContainsKey("CompatibleFixture") &&
            !Encoding.UTF8.GetString(bytes).Contains("CompatibleFixture"), "Compatible local root extension survives save but is not exported");
        var before=File.ReadAllBytes(path);
        Reject(() => transfer.WriteExport(path, bytes),"Export cannot overwrite primary");
        Reject(() => transfer.WriteExport(Path.Combine(dir,"other.json"), bytes),"Export cannot write managed data directory");
        var destination=Path.Combine(root,"export.json");
        File.WriteAllText(destination,"unrelated bytes");
        Reject(() => transfer.WriteExport(destination,bytes),"Export refuses to replace unrelated file contents");
        check(File.ReadAllText(destination)=="unrelated bytes","Unrelated export destination preserved");
        File.Delete(destination);
        transfer.WriteExport(destination, bytes);
        transfer.WriteExport(destination, bytes);
        check(File.ReadAllBytes(destination).SequenceEqual(bytes) && before.SequenceEqual(File.ReadAllBytes(path)), "Atomic external export preserves primary");
        if (!OperatingSystem.IsWindows())
        {
            var linked = Path.Combine(root,"linked.json");
            File.CreateSymbolicLink(linked,path);
            Reject(() => transfer.WriteExport(linked,bytes),"Export rejects symlink target");
            var linkedDir = Path.Combine(root,"linked-dir");
            Directory.CreateSymbolicLink(linkedDir,dir);
            Reject(() => transfer.WriteExport(Path.Combine(linkedDir,"data.json"),bytes),"Export rejects symlink ancestor");
        }
        foreach(var bad in new[]{"{\"Format\":\"LootDrop-Version2-Library\",\"Schema\":1,\"Library\":{}}",
            "{\"Format\":\"LootDrop-Version2-Library\",\"Schema\":1,\"Library\":{\"Games\":[],\"Schema\":2}}",
            "{\"Format\":\"LootDrop-Version2-Library\",\"Schema\":1,\"Schema\":1,\"Library\":{\"Games\":[]}}"})
            Reject(() => transfer.PreviewExport(Encoding.UTF8.GetBytes(bad)),"Import rejects absent Games, future schema or duplicate key");
        check(transfer.PreviewExport(bytes).GameCount==1,"Valid existing export preview preserves count");
        var backup = Directory.GetFiles(Path.Combine(dir,"Backups")).Single();
        File.WriteAllText(backup,"{}");
        Reject(() => transfer.PreviewBackup(Path.GetFileName(backup)), "Malformed backup cannot preview as empty");
        Reject(() => library.Save(library.Load()), "Malformed daily backup cannot be overwritten");
        check(File.ReadAllText(backup)=="{}" && before.SequenceEqual(File.ReadAllBytes(path)),"Malformed backup and valid primary preserved");

        // Legacy stream deserializer accepted a leading UTF-8 BOM; preserve original snapshot bytes.
        var bomDir=Path.Combine(root,"bom"); Directory.CreateDirectory(bomDir);
        var bomLibrary=new LocalLibraryService(bomDir); var bomPath=Path.Combine(bomDir,"library.json");
        byte[] Bom(byte[] input) => new byte[]{0xef,0xbb,0xbf}.Concat(input).ToArray();
        var bomPrimary=Bom(Encoding.UTF8.GetBytes("{\"Games\":[]}")); File.WriteAllBytes(bomPath,bomPrimary);
        check(bomLibrary.Load().Games.Count==0,"UTF-8 BOM primary remains readable");
        bomLibrary.Save(new LibraryState());
        var bomTransfer=new LibraryTransferService(bomLibrary);
        var bomBackup=bomTransfer.Backups().Single().Name;
        check(File.ReadAllBytes(Path.Combine(bomDir,"Backups",bomBackup)).SequenceEqual(bomPrimary) &&
            bomTransfer.PreviewBackup(bomBackup).GameCount==0,"BOM backup stays byte-exact and reviewable");
        check(bomTransfer.PreviewExport(Bom(bomTransfer.Export())).GameCount==0,"BOM portable export remains importable");
        byte[] PaddedLibrary(int size)
        {
            var result=new byte[size]; Array.Fill(result,(byte)' ');
            Encoding.UTF8.GetBytes("{\"Games\":[]}").CopyTo(result,0);
            return result;
        }
        var exactlyMax=PaddedLibrary(LibraryTransferService.MaxBytes);
        check(LibraryTransferService.Parse(exactlyMax).Games.Count==0,"Valid padded JSON exactly at original byte limit parses");
        bool bomOverLimitRejected=false;
        try { LibraryTransferService.Parse(Bom(exactlyMax)); }
        catch(IOException ex) { bomOverLimitRejected=ex.Message.Contains("exceeds 8 MiB",StringComparison.Ordinal); }
        check(bomOverLimitRejected,"Adding BOM to valid exactly-limit JSON triggers size-specific rejection");
        check(LibraryTransferService.Parse(Bom(PaddedLibrary(LibraryTransferService.MaxBytes-3))).Games.Count==0,
            "Valid BOM-prefixed padded JSON exactly at original byte limit parses");
        Reject(() => LibraryTransferService.Parse(Bom(bomPrimary)),"Repeated BOM is not silently removed");
        var aliasDir=Path.Combine(root,"alias-serialize"); var aliasStore=new LocalLibraryService(aliasDir);
        var aliasState=new LibraryState { CompatibleFields = new() { ["sortIndex"]=JsonSerializer.SerializeToElement(2) } };
        Reject(() => aliasStore.Save(aliasState),"Serialized case-variant alias is rejected before commit");
        check(!aliasStore.HasSavedLibrary,"Failed validation creates no unreadable primary");

        // Actual headless refresh and failure-warning paths, with disabled background networking.
        var windowDir=Path.Combine(root,"window");
        var store=new LocalLibraryService(windowDir);
        store.Save(new LibraryState { Games=new(){ new SavedGame { Id=17, Title="Known good", IsClaimed=true, IsWishlisted=true, ClaimUrl="https://independent-store.com/good" } } });
        GameOffer incoming=new(){Id=17,Title="Invalid",ClaimUrl="https://independent-store.com/"+new string('x',4097)};
        var window=new MainWindow(store,false,new[]{new FeedProvider("GamerPower",_=>Task.FromResult<IReadOnlyList<GameOffer>>(new[]{incoming}))});
        window.Show(); TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        var saved=store.Load().Games.Single();
        check(saved.Title=="Known good" && saved.IsClaimed && saved.IsWishlisted &&
            window.FindControl<TextBlock>("SourceHealthText")!.Text!.Contains("Unavailable"),"Invalid URL refresh preserves metadata and flags, marks provider unavailable");
        incoming=new(){Id=17,Title="Invalid cover",ClaimUrl="https://independent-store.com/good", ImageUrl="https://gamerpower.com/"+new string('x',4097)};
        TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        check(store.Load().Games.Single().Title=="Known good", "Oversized cover URL cannot poison saved metadata");
        Reject(() => FeedCacheService.ValidateLiveBatch("GamerPower", new[]{new GameOffer { Id=17, Title="Valid" },
            new GameOffer { Id=18, Title="Invalid route", ClaimUrl="file:///fixture" }}), "Mixed invalid provider batch fails closed");
        incoming=new(){Id=17,Title="Updated",ClaimUrl="https://independent-store.com/updated"};
        TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        saved=store.Load().Games.Single();
        check(saved.Title=="Updated" && saved.IsClaimed && saved.IsWishlisted,"Valid refresh still updates metadata and preserves flags");
        var current=Path.Combine(windowDir,"library.json");
        var good=File.ReadAllBytes(current);
        File.WriteAllText(current,"{}");
        TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        check(window.FindControl<Border>("LibrarySaveWarning")!.IsVisible && File.ReadAllText(current)=="{}","Save failure persists through refresh status and preserves wrong-root primary");
        var startOperation=typeof(MainWindow).GetMethod("StartLibraryOperation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var operationField=typeof(MainWindow).GetField("_libraryOperation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        check(!(bool)startOperation.Invoke(window,new object[]{false})!,"Existing failed save blocks export before picker");
        check((bool)startOperation.Invoke(window,new object[]{true})! && window.FindControl<Border>("LibrarySaveWarning")!.IsVisible,
            "Reviewed recovery remains available without clearing save warning");
        operationField.SetValue(window,false); // Simulate cancellation of the recovery review, no file mutation.
        File.WriteAllBytes(current,good);
        check(!(bool)startOperation.Invoke(window,new object[]{false})!,"Restoring readable disk alone does not clear unsaved warning or allow stale export");
        window.FindControl<Button>("RetryLibrarySaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        check(!window.FindControl<Border>("LibrarySaveWarning")!.IsVisible,"Successful explicit retry clears warning");
        window.AllowExit(); window.Close();
        RunProviderEnvelopeChecks(check, root);
    }

    private static void RunProviderEnvelopeChecks(Action<bool,string> check, string root)
    {
        byte[] Read(string value) => Encoding.UTF8.GetBytes(value);
        void Reject(Func<byte[],IReadOnlyList<GameOffer>> parse, string text, string name)
        {
            try { parse(Read(text)); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            { check(true,name); return; }
            throw new Exception("Accepted malformed feed: " + name);
        }
        const string EpicEmpty = "{\"data\":{\"Catalog\":{\"searchStore\":{\"elements\":[]}}}}";
        foreach (var (name, parse) in new (string, Func<byte[],IReadOnlyList<GameOffer>>)[]{
            ("GamerPower", GamerPowerService.ParseGiveaways), ("CheapShark", AdditionalGiveawayService.ParseCheapSharkDeals) })
        {
            foreach(var bad in new[] {"null","{}","[null]","[{}]"})
                Reject(parse,bad,name + " rejects malformed envelope/row");
            check(parse(Read("[]")).Count==0,name+" accepts actual empty array");
        }
        foreach(var bad in new[] {"null","[]","{}", "{\"data\":{\"Catalog\":{\"searchStore\":{\"elements\":null}}}}",
            "{\"data\":{\"Catalog\":{\"searchStore\":{\"elements\":[null]}}}}"})
            Reject(AdditionalGiveawayService.ParseEpicGiveaways,bad,"Epic rejects malformed catalog envelope");
        check(AdditionalGiveawayService.ParseEpicGiveaways(Read(EpicEmpty)).Count==0,"Epic accepts valid empty catalog");
        var epicMixed=JsonSerializer.SerializeToUtf8Bytes(new { data=new { Catalog=new { searchStore=new { elements=new object[]{
            new { offerType="ADD_ON" },
            new { title="Base fixture", offerType="BASE_GAME", id="fixture-base", productSlug="fixture-base",
                price=new { totalPrice=new { originalPrice=2000, discountPrice=0 } },
                promotions=new { promotionalOffers=new[]{new { promotionalOffers=new[]{new { discountSetting=new { discountPercentage=0 },
                    startDate=DateTimeOffset.UtcNow.AddDays(-1).ToString("O"), endDate=DateTimeOffset.UtcNow.AddDays(1).ToString("O") }} }} } }
        } } } } });
        check(AdditionalGiveawayService.ParseEpicGiveaways(epicMixed).Single().Title=="Base fixture","Irrelevant malformed add-on does not block valid Epic base game");
        check(GamerPowerService.ParseGiveaways(Read("[{\"id\":1,\"title\":\"Inactive fixture\",\"status\":\"Expired\"}]")).Count==0,
            "Valid inactive GamerPower listing is not an error");
        check(AdditionalGiveawayService.ParseCheapSharkDeals(Read("[{\"title\":\"Paid fixture\",\"dealID\":\"fixture\",\"salePrice\":\"5.00\",\"normalPrice\":\"10.00\"}]")).Count==0,
            "Valid non-free CheapShark listing is filtered");
        var dir=Path.Combine(root,"provider-envelopes");
        var store=new LocalLibraryService(dir);
        var cache=new FeedCacheService(dir);
        foreach(var source in FeedCacheService.Sources)
            cache.Save(source,new[]{new GameOffer { SourceName=source, Id=71,Title=source+" cached fixture" }});
        bool empty=false;
        var window=new MainWindow(store,false,new FeedProvider[]{
            new("GamerPower", _=>Task.FromResult(GamerPowerService.ParseGiveaways(Read(empty?"[]":"null")))),
            new("CheapShark", _=>Task.FromResult(AdditionalGiveawayService.ParseCheapSharkDeals(Read(empty?"[]":"{}")))),
            new("Epic Games", _=>Task.FromResult(AdditionalGiveawayService.ParseEpicGiveaways(Read(EpicEmpty))))
        });
        window.Show(); TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        var health=window.FindControl<TextBlock>("SourceHealthText")!.Text!;
        check(cache.Load("GamerPower")!.Games.Count==1 && cache.Load("CheapShark")!.Games.Count==1 &&
            cache.Load("Epic Games")!.Games.Count==0 && health.Contains("GamerPower: Unavailable") &&
            health.Contains("CheapShark: Unavailable") && health.Contains("Epic Games: OK"),
            "Mixed refresh preserves malformed providers' cache and retires genuine empty provider");
        empty=true;
        TestSigning.Wait(window.RefreshAsync()); Dispatcher.UIThread.RunJobs();
        check(cache.Load("GamerPower")!.Games.Count==0 && cache.Load("CheapShark")!.Games.Count==0,
            "Genuine empty arrays retire old provider cache on subsequent refresh");
        window.AllowExit(); window.Close();
    }
}
