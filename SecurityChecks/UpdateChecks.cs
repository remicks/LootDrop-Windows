using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;

internal static class UpdateChecks
{
    private static readonly byte[] Payload=Encoding.UTF8.GetBytes("MZ synthetic inert package fixture — never executed");
    private static string Digest=>"sha256:"+Convert.ToHexString(SHA256.HashData(Payload)).ToLowerInvariant();
    public static object Release(string tag="v0.8.0",bool pre=false,bool draft=false,string? assetUrl=null,string? digest=null,long? size=null,bool signed=true,byte[]? sums=null,string? signature=null)
    {
        var name="LootDrop-v2-"+tag.TrimStart('v')+"-Setup.exe";
        var setup=new{name,state="uploaded",size=size??Payload.Length,digest=digest??Digest,browser_download_url=assetUrl??("https://github.com/"+UpdateService.Repository+"/releases/download/"+tag+"/"+name)};
        var assets=signed?new object[]{setup}.Concat(TestSigning.Assets(tag,sums??TestSigning.SumsFor((name,Digest[7..])),signature)).ToArray():new object[]{setup};
        return new {tag_name=tag,prerelease=pre,draft,html_url=UpdateService.ReleasesUrl+"/tag/"+tag,body="Synthetic release notes. No real installer execution.",assets};
    }
    private static byte[] Json(params object[] releases)=>JsonSerializer.SerializeToUtf8Bytes(releases);
    private static UpdateRelease Parse(object release)=>UpdateService.SelectRelease(Json(release),true)!;
    public static void RunStableTransition(Action<bool, string> check)
    {
        var releases = Json(Release("v0.8.9", pre: true), Release("v1.0.0", draft: true),
            Release("v1.0.0", pre: false), Release("v0.8.8", pre: true));
        foreach (var includeTester in new[] { false, true })
        {
            var stable = UpdateService.SelectRelease(releases, includeTester);
            check(stable is { Prerelease: false, Signed: true } && stable.Tag == "v1.0.0" &&
                  UpdateService.IsNewer(stable, new Version(0,8,9)) &&
                  stable.Assets.Single().Name == "LootDrop-v2-1.0.0-Setup.exe",
                $"Stable v1.0.0 offers a compatible signed setup from v0.8.9 whether tester releases are included: {includeTester}");
        }
    }

    public static async Task RunCore(Action<bool,string> check,string root)
    {
        RunStableTransition(check);
        check(UpdateService.SelectRelease(Json(),false)==null,"No release produces no available update");
        check(UpdateService.SelectRelease(Json(Release(pre:true)),false)==null,"Tester prereleases are excluded without opt-in");
        check(UpdateService.SelectRelease(Json(Release(pre:true)),true)!.Prerelease,"Tester prereleases require explicit opt-in");
        check(UpdateService.SelectRelease(Json(Release(draft:true)),true)==null,"Drafts are never offered");
        check(UpdateService.SelectRelease(Json(Release("v0.7.9"),Release("v0.7.10")),false)!.Tag=="v0.7.10","Version comparison is numeric, not lexical or response order");
        var release=Parse(Release());
        check(!UpdateService.IsNewer(release,new Version(0,8,0,0)) && !UpdateService.IsNewer(release,new Version(0,9,0)) && UpdateService.IsNewer(release,new Version(0,7,9)),"Equal, older and newer versions compare consistently across assembly revision forms");
        foreach(var bad in new[]{"v../evil","v0.8.0-rc1","v0.8","v999999999.8.0","v0.8.0.1"})
            check(UpdateService.SelectRelease(Json(Release(bad)),true)==null,"Unsupported or unsafe release tag is ignored");
        foreach(var url in new[]{"https://evil.com/file.exe","http://github.com/remicks/LootDrop-Windows/releases/download/v0.8.0/a.exe","https://github.com.evil.com/a","https://user@github.com/a","https://github.com/other/repo/releases/download/v0.8.0/a.exe","file:///C:/bad.exe"})
            check(Parse(Release(assetUrl:url)).Assets.Count==0,"Foreign/unsafe update package URL is not downloadable");
        foreach(var digest in new[]{"","sha256:bad","sha1:"+new string('a',64)})
            check(Parse(Release(digest:digest)).Assets.Count==0,"Missing or malformed package digest disables download");
        check(Parse(Release(size:UpdateService.MaxDownloadBytes+1)).Assets.Count==0 && Parse(Release(size:0)).Assets.Count==0,"Zero and excessive package sizes are rejected");
        check(UpdateService.SelectRelease(Json(Release("v0.8.0"),Release("v0.9.0",digest:"bad")),false)!.Assets.Count==0,"Broken latest metadata never silently offers an older installer");
        var malformed=false;try{UpdateService.SelectRelease(Encoding.UTF8.GetBytes("{bad"),false);}catch(JsonException){malformed=true;}check(malformed,"Malformed update JSON fails closed");
        var folder=Path.Combine(root,"update-download");Directory.CreateDirectory(folder);
        async Task Rejected(Func<HttpRequestMessage,HttpResponseMessage> reply,string name)
        {
            var sub=Path.Combine(folder,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sub);
            using var client=new HttpClient(new UpdateHandler(reply));var service=TestSigning.Service(client);var failed=false;
            try{await service.DownloadAsync(release,release.Assets[0],sub,default);}catch(Exception ex) when(ex is IOException or InvalidDataException or HttpRequestException){failed=true;}
            check(failed && Directory.GetFiles(sub).Length==0,name);
        }
        using(var client=new HttpClient(new UpdateHandler(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Json(Release()))})))
            check((await TestSigning.Service(client).CheckAsync(false,default))!.Tag=="v0.8.0","Checker retrieves and parses only the fixed GitHub metadata endpoint");
        using(var guardClient=new HttpClient(new UpdateHandler(_=>throw new Exception("Untrusted path dispatched"))))
        {
            var blocked=false;try{await TestSigning.Service(guardClient).DownloadAsync(release,release.Assets[0],@"\\untrusted-server\share",default);}catch(IOException){blocked=true;}
            check(blocked,"UNC download folder is rejected before network filesystem access");
            blocked=false;try{await TestSigning.Service(guardClient).DownloadAsync(release with {Tag="../escape"},release.Assets[0],folder,default);}catch(InvalidDataException){blocked=true;}
            check(blocked,"Forged release record cannot bypass tag/path validation at download time");
        }
        var requests=new List<string>();
        using(var client=new HttpClient(new UpdateHandler(req=>
        {
            requests.Add(req.RequestUri!.AbsoluteUri);
            if(req.RequestUri.Host=="github.com") {var response=new HttpResponseMessage(HttpStatusCode.Found);response.Headers.Location=new Uri("https://release-assets.githubusercontent.com/inert-fixture?sig=fixture");return response;}
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Payload)};
        })))
        {
            var saved=await TestSigning.Service(client).DownloadAsync(release,release.Assets[0],folder,default);
            check(File.ReadAllBytes(saved).SequenceEqual(Payload) && requests.Count==2,"Trusted GitHub asset redirect saves bytes only after size and SHA256 match");
            var count=requests.Count;var rejected=false;try{await TestSigning.Service(client).DownloadAsync(release,release.Assets[0],folder,default);}catch(IOException){rejected=true;}
            check(rejected && requests.Count==count && File.ReadAllBytes(saved).SequenceEqual(Payload),"Existing downloads are not overwritten and no request is made");
        }
        foreach(var redirect in new[]{"https://evil.com/installer","http://release-assets.githubusercontent.com/file","https://release-assets.githubusercontent.com.evil.com/file","https://127.0.0.1/file","https://user@release-assets.githubusercontent.com/file"})
            await Rejected(_=>{var response=new HttpResponseMessage(HttpStatusCode.Found);response.Headers.Location=new Uri(redirect);return response;},"Unsafe update redirect blocked without saving a package");
        await Rejected(_=>{var response=new HttpResponseMessage(HttpStatusCode.Found);response.Headers.Location=new Uri("https://github.com/loop");return response;},"Redirect loops are bounded and leave no partial download");
        await Rejected(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[Payload.Length])},"SHA256 mismatch removes incomplete package");
        await Rejected(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[Payload.Length-1])},"Truncated package is rejected without leaving a file");
        await Rejected(_=>new HttpResponseMessage(HttpStatusCode.OK){Content=new UnknownLengthContent(new byte[Payload.Length+1])},"Chunked oversized package is stopped at the expected byte limit");
        await Rejected(_=>new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),"Server failure never creates a package");
        // Signed checksum lists (0.8.3): nothing is downloaded unless the list is signed with the release key, names this
        // tag, and lists the same SHA-256 GitHub reports for the package.
        check(release.Signed && !Parse(Release("v0.8.1",signed:false)).Signed,"A release offers its signed checksum list, and an unsigned release is marked unsigned");
        async Task SignatureRefused(object fixture,string name,string? key=null)
        {
            var sub=Path.Combine(folder,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sub);var packages=0;
            using var client=new HttpClient(new UpdateHandler(_=>{packages++;return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Payload)};}));
            var candidate=Parse(fixture);var refused=false;
            try{await new UpdateService(client){SigningKey=key??TestSigning.PublicKey}.DownloadAsync(candidate,candidate.Assets[0],sub,default);}catch(InvalidDataException){refused=true;}
            check(refused && packages==0 && Directory.GetFiles(sub).Length==0,name);
        }
        await SignatureRefused(Release("v0.8.1",signed:false),"An unsigned release is refused before its package is requested");
        using(var other=ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var list=TestSigning.SumsFor(("LootDrop-v2-0.8.2-Setup.exe",Digest[7..]));
            await SignatureRefused(Release("v0.8.2",sums:list,signature:TestSigning.Sign("v0.8.2",list,other)),"A list signed with another key is refused");
        }
        var genuine=TestSigning.SumsFor(("LootDrop-v2-0.8.3-Setup.exe",Digest[7..]));
        await SignatureRefused(Release("v0.8.3",sums:genuine.Concat("0000000000000000000000000000000000000000000000000000000000000000  extra.exe\n"u8.ToArray()).ToArray(),signature:TestSigning.Sign("v0.8.3",genuine)),"A changed checksum list is refused");
        await SignatureRefused(Release("v0.8.4",sums:TestSigning.SumsFor(("LootDrop-v2-0.8.4-Setup.exe",Digest[7..])),signature:TestSigning.Sign("v0.8.0",genuine)),"A signature made for another release tag is refused");
        await SignatureRefused(Release("v0.8.5",sums:TestSigning.SumsFor(("LootDrop-v2-0.8.5-Setup.exe",new string('a',64)))),"A signed list that disagrees with GitHub's checksum is refused");
        await SignatureRefused(Release("v0.8.6",signature:"not base64!"),"A malformed signature is refused");
        await SignatureRefused(Release("v0.8.7"),"Synthetic test signatures don't verify against the real LootDrop release key",UpdateSignature.PublicKey);
        using(var real=ECDsa.Create()){real.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdateSignature.PublicKey),out _);check(real.KeySize==256,"The embedded release key is a P-256 public key");}
        check(Encoding.UTF8.GetString(UpdateSignature.Payload("v1.2.3","x"u8.ToArray()))=="remicks/LootDrop-Windows update signature v1\nv1.2.3\nx","The signed text names the repository and the release tag");
        var script=File.ReadAllText(Path.Combine(Repo(),"Sign-Release.ps1"));
        check(script.Contains("'LootDrop-v2-{version}-SHA256SUMS.txt'") && script.Contains("update signature v1") && !script.Contains("BEGIN PRIVATE KEY") && script.Contains("$PublishArgs = @()"),"Sign-Release.ps1 signs the same text for LootDrop's checksum list, holds no key, and keeps prereleases as prereleases");
        using(var cancel=new CancellationTokenSource())
        using(var client=new HttpClient(new UpdateHandler(_=>throw new Exception("Cancelled request dispatched"))))
        {cancel.Cancel();var cancelled=false;try{await TestSigning.Service(client).DownloadAsync(release,release.Assets[0],Path.Combine(folder,"cancel"),cancel.Token);}catch(OperationCanceledException){cancelled=true;}catch(IOException){Directory.CreateDirectory(Path.Combine(folder,"cancel"));try{await TestSigning.Service(client).DownloadAsync(release,release.Assets[0],Path.Combine(folder,"cancel"),cancel.Token);}catch(OperationCanceledException){cancelled=true;}}check(cancelled && Directory.GetFiles(Path.Combine(folder,"cancel")).Length==0,"Cancelled download cannot persist or execute a file");}
    }
    public static void RunWindow(Action<bool,string> check,string root,bool screenshots)
    {
        var requests=0;var fail=false;
        using var client=new HttpClient(new UpdateHandler(_=>{requests++;return new HttpResponseMessage(fail?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK){Content=new ByteArrayContent(Json(Release("v9.0.0",pre:true)))};}));
        var window=new MainWindow(new LocalLibraryService(Path.Combine(root,"updates-ui")),false,updateService:TestSigning.Service(client));window.Show();
        check(requests==0 && window.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked==false && !window.FindControl<Border>("UpdateChannelNotice")!.IsVisible,"No startup update request in checks; a new library gets stable releases without a channel notice");
        window.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked=true;
        TestSigning.Wait(window.CheckForUpdatesAsync());Dispatcher.UIThread.RunJobs();
        check(requests==1 && window.FindControl<TextBlock>("UpdateStatusText")!.Text!.Contains("v9.0.0") && window.FindControl<Button>("DownloadUpdateButton")!.IsEnabled,"Real update UI shows a newer tester release and enables its validated download");
        window.FindControl<Button>("NavSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
        window.FindControl<StackPanel>("SettingsSubmenu")!.Children.OfType<Button>().Single(b=>b.Tag as string=="updates").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.FindControl<Border>("UpdatesPanel")!.BringIntoView();Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if(screenshots){using var frame=window.CaptureRenderedFrame();frame!.Save(Path.Combine(AppContext.BaseDirectory,"theme-screenshots","Update-Checker.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());}
        window.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked=false;
        check(!window.FindControl<Button>("DownloadUpdateButton")!.IsEnabled && !window.FindControl<Button>("ReleaseNotesButton")!.IsEnabled,"Changing update channel clears stale actions");
        fail=true;TestSigning.Wait(window.CheckForUpdatesAsync());Dispatcher.UIThread.RunJobs();
        check(!window.FindControl<Button>("DownloadUpdateButton")!.IsEnabled && window.FindControl<TextBlock>("UpdateStatusText")!.Text!.Contains("Could not check"),"Failed update check does not claim up-to-date or retain stale download");
        window.AllowExit();window.Close();

        // A library saved while tester prereleases were the default moves to stable releases once; a later opt-in is kept.
        var legacyLibrary=new LocalLibraryService(Path.Combine(root,"updates-legacy-channel"));
        Directory.CreateDirectory(legacyLibrary.DataDirectory);
        File.WriteAllText(Path.Combine(legacyLibrary.DataDirectory,"library.json"),"{\"Games\":[],\"IncludePrereleases\":true,\"CheckUpdatesAutomatically\":true}");
        var legacy=new MainWindow(legacyLibrary,false,updateService:TestSigning.Service(client));legacy.Show();Dispatcher.UIThread.RunJobs();
        check(legacy.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked==false && legacy.FindControl<Border>("UpdateChannelNotice")!.IsVisible &&
            legacy.FindControl<TextBlock>("UpdateChannelMovedText")!.IsVisible && legacy.FindControl<TextBlock>("ChannelStatusText")!.Text=="Channel: Stable releases only" &&
            !legacyLibrary.Load().IncludePrereleases && legacyLibrary.Load().UpdateChannelVersion==MainWindow.CurrentUpdateChannelVersion,
            "A library on the old tester default moves to stable releases, saves the move and says how to switch back");
        legacy.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked=true;Dispatcher.UIThread.RunJobs();
        legacy.AllowExit();legacy.Close();
        var reopened=new MainWindow(legacyLibrary,false,updateService:TestSigning.Service(client));reopened.Show();Dispatcher.UIThread.RunJobs();
        check(reopened.FindControl<CheckBox>("IncludePrereleasesCheck")!.IsChecked==true && !reopened.FindControl<Border>("UpdateChannelNotice")!.IsVisible && legacyLibrary.Load().IncludePrereleases,
            "Turning tester prereleases back on after the move is kept, with no second notice");
        reopened.AllowExit();reopened.Close();
    }
    public static async Task RunLive()
    {
        var service=new UpdateService();
        var stable=await service.CheckAsync(false,default);
        Console.WriteLine("LIVE UPDATES stable: " + (stable?.Tag ?? "no published stable release"));
        var release=await service.CheckAsync(true,default) ?? throw new Exception("No live tester release found");
        if(!UpdateService.IsNewer(release,new Version(0,7,8)))throw new Exception("Older client did not detect live update");
        Console.WriteLine($"LIVE UPDATES tester: {release.Tag}; packages: {release.Assets.Count}; simulated 0.7.8 detects update: True; installed {UpdateService.CurrentVersionText} newer available: {UpdateService.IsNewer(release,UpdateService.CurrentVersion)}");
        var asset=release.Assets.Single(a=>a.Name.EndsWith("-Setup.exe",StringComparison.Ordinal));
        var folder=Path.Combine(AppContext.BaseDirectory,"live-update-download-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var path=await service.DownloadAsync(release,asset,folder,default);
        using var input=File.OpenRead(path);var hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        if(hash!=asset.Sha256 || input.Length!=asset.Size)throw new Exception("Live download verification failed");
        Console.WriteLine($"LIVE DOWNLOAD verified: {asset.Name}; bytes: {input.Length}; SHA256: {hash}; executed: False");
    }
    private static string Repo()
    {
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(dir!=null && !File.Exists(Path.Combine(dir.FullName,"LootDrop.csproj"))) dir=dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException();
    }
    private sealed class UpdateHandler(Func<HttpRequestMessage,HttpResponseMessage> reply):HttpMessageHandler
    {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){token.ThrowIfCancellationRequested();if(TestSigning.Respond(request) is {} signed)return Task.FromResult(signed);return Task.FromResult(reply(request));}}
    private sealed class UnknownLengthContent(byte[] bytes):HttpContent
    {protected override bool TryComputeLength(out long length){length=0;return false;}protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>stream.WriteAsync(bytes).AsTask();}
}


