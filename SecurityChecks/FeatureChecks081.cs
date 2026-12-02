using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Models;
using LootDrop.Services;
using LootDrop.Views;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;

// 0.8.1: Steam store info and look-it-up links in Details, the worth line and Hide claimed.
internal static class FeatureChecks081
{
    const string Search = "{\"total\":3,\"items\":[{\"type\":\"app\",\"name\":\"Bread & Fred\",\"id\":1607680},{\"type\":\"app\",\"name\":\"Bread & Fred Soundtrack\",\"id\":2448160},{\"type\":\"app\",\"name\":\"Bread & Fred Demo\",\"id\":1763000}]}";
    static string Details(int id, string name = "Bread &amp; Fred") => "{\"" + id + "\":{\"success\":true,\"data\":{\"name\":\"" + name + "\",\"short_description\":\"Grab your best bud <b>for</b> a co-op climb.\\u0007\",\"genres\":[{\"description\":\"Action\"},{\"description\":\"Indie\"}],\"release_date\":{\"date\":\"May 23, 2023\"},\"developers\":[\"SandCastles Studio\"],\"metacritic\":{\"score\":82},\"recommendations\":{\"total\":4321}}}}";

    public static void RunCore(Action<bool,string> check)
    {
        check(GameInfoService.CleanTitle("Dwarven Realms (Steam) Key Giveaway")=="Dwarven Realms" && GameInfoService.CleanTitle("Contractor: The Clean Up Part 2 (Epic Games) Giveaway")=="Contractor: The Clean Up Part 2" && GameInfoService.CleanTitle("Bread and Fred")=="Bread and Fred","Giveaway wording and store tags are removed from names before lookups");
        check(GameInfoService.Normalize("Bread & Fred™")==GameInfoService.Normalize("bread AND fred"),"Name matching ignores case, symbols and & versus and");
        check(GameInfoService.AppIdFromUrl("https://store.steampowered.com/app/1607680/Bread__Fred/")==1607680 && GameInfoService.AppIdFromUrl("https://store.steampowered.com.evil.com/app/5/")==null && GameInfoService.AppIdFromUrl("https://store.steampowered.com/sub/5/")==null && GameInfoService.AppIdFromUrl("http://store.steampowered.com/app/5/")==null,"A Steam app ID is taken only from a real HTTPS Steam app link");
        check(GameInfoService.PickExactMatch(Encoding.UTF8.GetBytes(Search),"Bread and Fred")==1607680,"Steam search accepts the one exact-name match and skips soundtrack and demo");
        check(GameInfoService.PickExactMatch(Encoding.UTF8.GetBytes(Search),"Bread")==null && GameInfoService.PickExactMatch(Encoding.UTF8.GetBytes("{\"items\":[{\"type\":\"app\",\"name\":\"Twin\",\"id\":1},{\"type\":\"app\",\"name\":\"Twin\",\"id\":2}]}"),"Twin")==null,"A partial name or two same-named games gives no match instead of a guess");
        check(GameInfoService.PickExactMatch(Encoding.UTF8.GetBytes("{broken"),"x")==null && GameInfoService.ParseDetails(Encoding.UTF8.GetBytes("{\"5\":{\"success\":false}}"),5,false)==null,"Broken or unsuccessful Steam answers show nothing");
        var info=GameInfoService.ParseDetails(Encoding.UTF8.GetBytes(Details(1607680)),1607680,false)!;
        check(info.Name=="Bread & Fred" && info.Summary=="Grab your best bud for a co-op climb." && info.MetaLine=="Action, Indie · Released May 23, 2023 · SandCastles Studio","Store text is decoded to plain words without markup or control characters");
        check(info.ScoreLine.StartsWith("Metacritic 82 · ") && info.ScoreLine.Contains("Steam recommendations") && info.MatchNote.Contains("exact name"),"Score line shows Metacritic and recommendations and says how the game was matched");
        check(GameInfoService.Plain(new string('a',900),600).Length==600,"Long store text is capped");

        var now=new DateTime(2026,12,2,12,0,0,DateTimeKind.Utc);
        check(GameOffer.TimeLeft(null,now)=="No end date listed" && GameOffer.TimeLeft(now.AddMinutes(-1),now)=="Ended" && GameOffer.TimeLeft(now.AddMinutes(30),now)=="Ends within the hour" && GameOffer.TimeLeft(now.AddHours(5.2),now)=="Ends in 6 h" && GameOffer.TimeLeft(now.AddHours(30),now)=="1 day left" && GameOffer.TimeLeft(now.AddDays(3.5),now)=="3 days left","Time left reads naturally from hours to days");
        check(new GameOffer{OriginalValue=14.99m,ExpiresAtUtc=DateTime.UtcNow.AddDays(2.5)}.WorthLine.EndsWith(" value · 2 days left"),"Cards show value and time left together");

        check(GameLinks.Sites.Count==7 && GameLinks.Sites.All(s=>GameLinks.TryBuild(s.Id,"Bread & Fred (Steam) Giveaway",null,out var u) && u.IdnHost==s.Host && u.Scheme=="https"),"Every look-it-up button builds an HTTPS address on its own fixed site");
        check(GameLinks.TryBuild("nexus","Bread & Fred (Steam) Giveaway",null,out var nexus) && nexus.AbsoluteUri=="https://www.nexusmods.com/search?keyword=Bread%20%26%20Fred","Searches use the cleaned, escaped game name");
        check(GameLinks.TryBuild("steam","x",1607680,out var steam) && steam.AbsoluteUri=="https://store.steampowered.com/app/1607680/" && GameLinks.TryBuild("steamdb","x",1607680,out var db) && db.AbsolutePath=="/app/1607680/","A known Steam app opens its own Steam and SteamDB pages");
        check(GameLinks.TryBuild("youtube","Evil/../../?x=1#frag",null,out var yt) && yt.IdnHost=="www.youtube.com" && !yt.AbsoluteUri.Contains('#') && !GameLinks.TryBuild("evil","x",null,out _) && !GameLinks.TryBuild("pcgw","   ",null,out _),"Odd names can't change the destination, and unknown sites or empty names open nothing");

        var asked=new List<string>();
        var service=new GameInfoService((url,_)=>{asked.Add(url);return Task.FromResult(Encoding.UTF8.GetBytes(url.Contains("storesearch")?Search:Details(1607680)));});
        var offer=new GameOffer{Title="Bread and Fred (Epic Games) Giveaway",ClaimUrl="https://store.epicgames.com/p/bread"};
        var found=service.LookupAsync(offer,default).GetAwaiter().GetResult();
        service.LookupAsync(offer,default).GetAwaiter().GetResult();
        check(found?.AppId==1607680 && !found.FromClaimLink && asked.Count==2 && asked.All(u=>u.StartsWith("https://store.steampowered.com/api/")) && asked[0].Contains("term=Bread%20and%20Fred"),"Lookup searches Steam by cleaned name, then reads details, and repeats come from memory");
        asked.Clear();
        var linked=service.LookupAsync(new GameOffer{Title="Anything",ClaimUrl="https://store.steampowered.com/app/1607680/"},default).GetAwaiter().GetResult();
        check(linked?.FromClaimLink==true && asked.Count==1 && asked[0].Contains("appdetails?appids=1607680"),"A Steam claim link skips the name search");
    }

    public static void RunWindow(Action<bool,string> check,string root,bool screenshots)
    {
        var library=new LocalLibraryService(Path.Combine(root,"features-081"));
        library.Save(new LibraryState { Games=new(){
            new SavedGame { Id=811,Title="Bread and Fred (Epic Games) Giveaway",IsWishlisted=true,Platforms="PC",ClaimUrl="https://store.epicgames.com/p/bread",ExpiresAtUtc=DateTime.UtcNow.AddDays(3) },
            new SavedGame { Id=812,Title="Claimed fixture",IsClaimed=true,Platforms="PC",ClaimUrl="https://store.epicgames.com/p/claimed" } } });
        var window=new MainWindow(library,false); window.Show();
        void Settle(){Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();}
        T Field<T>(string name)=>(T)typeof(MainWindow).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        void Invoke(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,args);
        string Text(string name)=>window.FindControl<TextBlock>(name)!.Text ?? "";
        Settle();
        var offers=Field<ObservableCollection<GameOffer>>("AllOffers");
        var bread=offers.Single(o=>o.Id==811);
        void Open(){Invoke("Details_Click",new Button{Tag=bread},new RoutedEventArgs());Settle();}
        void CloseDetails(){Invoke("CloseOfferDetails");Settle();}

        Open();
        check(Text("GameInfoStatusText").Contains("isn't available") && window.FindControl<WrapPanel>("LookupLinksPanel")!.Children.Count==GameLinks.Sites.Count,"The checks window never contacts Steam, and Details lists every look-it-up button");
        check(Text("DetailsTimeLeftText").Contains("days left"),"Details shows the time left on the offer");
        CloseDetails();

        var asked=0;
        typeof(MainWindow).GetField("_gameInfo",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,new GameInfoService((url,_)=>{asked++;return Task.FromResult(Encoding.UTF8.GetBytes(url.Contains("storesearch")?Search:Details(1607680)));}));
        Open();
        check(window.FindControl<StackPanel>("GameInfoPanel")!.IsVisible && Text("GameInfoNameText")=="Bread & Fred" && Text("GameInfoScoreText").StartsWith("Metacritic 82") && Text("GameInfoMatchText").Contains("exact name"),"Details shows the matched Steam game's name, score and how it was matched");
        var steamButton=window.FindControl<WrapPanel>("LookupLinksPanel")!.Children.OfType<Button>().Single(b=>b.Tag as string=="steam");
        steamButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
        check(window.LastLookupUri?.AbsoluteUri=="https://store.steampowered.com/app/1607680/" && Text("LookupStatusText").Contains("store.steampowered.com"),"Steam page opens the matched app; the checks window only records it");
        window.FindControl<WrapPanel>("LookupLinksPanel")!.Children.OfType<Button>().Single(b=>b.Tag as string=="hltb").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
        check(window.LastLookupUri?.IdnHost=="howlongtobeat.com" && window.LastLookupUri.Query.Contains("Bread%20and%20Fred"),"Search buttons use the cleaned game name");
        if(screenshots){ using var frame=window.CaptureRenderedFrame(); frame!.Save(Path.Combine(AppContext.BaseDirectory,"theme-screenshots","Details-0.8.1.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        CloseDetails();

        Invoke("NavigateTo","settings"); Settle();
        window.FindControl<CheckBox>("LookupGameInfoCheck")!.IsChecked=false; Settle();
        Invoke("NavigateTo","discover"); Settle();
        var before=asked; Open();
        check(!library.Load().LookupGameInfo && asked==before && Text("GameInfoStatusText").Contains("is off") && !window.FindControl<StackPanel>("GameInfoPanel")!.IsVisible,"Turning Steam store info off is saved and stops lookups");
        CloseDetails();

        int Visible()=>Field<ObservableCollection<OfferGroup>>("VisibleGroups").Count;
        Invoke("NavigateTo","all"); Settle(); var allCount=Visible();
        offers.Add(new GameOffer{Id=813,Title="Live claimed fixture",Platforms="PC",ClaimUrl="https://store.epicgames.com/p/live",IsClaimed=true,PublishedAtUtc=DateTime.UtcNow});
        Invoke("NavigateTo","discover"); Settle(); var discoverBefore=Field<ObservableCollection<GameOffer>>("VisibleOffers").Count(o=>o.IsClaimed);
        window.FindControl<CheckBox>("HideClaimedCheck")!.IsChecked=true; Settle();
        var discoverAfter=Field<ObservableCollection<GameOffer>>("VisibleOffers").Count(o=>o.IsClaimed);
        Invoke("NavigateTo","claimed"); Settle(); var claimedCount=Visible();
        Invoke("NavigateTo","all"); Settle();
        check(library.Load().HideClaimedInDiscover && discoverAfter==0 && claimedCount==2 && Visible()==allCount+1,"Hide claimed is saved and only affects Discover-style pages, never Claimed Backlog or All Games");
        check(discoverBefore==1,"The live claimed fixture was shown in Discover before hiding");
        window.AllowExit(); window.Close(); Settle();
    }
}
