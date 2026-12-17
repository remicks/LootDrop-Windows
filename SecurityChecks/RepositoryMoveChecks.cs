using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LootDrop.Services;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Views;

internal static class RepositoryMoveChecks
{
    private sealed class Fixture(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    internal static async Task Run(Action<bool, string> check, string folder, bool checkUi = false)
    {
        const string tag = "v9.0.5";
        const string name = "LootDrop-v2-9.0.5-Setup.exe";
        const string portable = "LootDrop-v2-9.0.5-Portable-win-x64.zip";
        const string oldRepo = UpdateService.Repository;
        const string newRepo = UpdateService.OrganizationRepository;
        const string newApi = "https://api.github.com/repos/" + newRepo + "/releases?per_page=100";
        var inert = "not an installer"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(inert)).ToLowerInvariant();
        var sums = TestSigning.SumsFor((name, sha), (portable, sha));
        var sig = Encoding.ASCII.GetBytes(TestSigning.Sign(tag, sums));
        static string Root(string repo) => "https://github.com/" + repo + "/releases";
        string AssetPath(string repo, string file) => Root(repo) + "/download/" + tag + "/" + file;
        object Asset(string repo, string file) => new {
            name = file, state = "uploaded", size = inert.Length, digest = "sha256:" + sha,
            browser_download_url = AssetPath(repo, file)
        };
        byte[] Release(string repo, bool pre = false, string? sumRepo = null) => JsonSerializer.SerializeToUtf8Bytes(new[] {
            new { tag_name = tag, draft = false, prerelease = pre, html_url = Root(repo) + "/tag/" + tag,
                assets = new[] { Asset(repo, name), Asset(repo, portable), Asset(sumRepo ?? repo, UpdateSignature.SumsName(tag)),
                    Asset(repo, UpdateSignature.SignatureName(tag)) } }
        });
        static HttpResponseMessage Data(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        var requests = new List<string>();
        bool prerelease = false, mixed = false, invalid = false;
        using var http = new HttpClient(new Fixture(request => {
            var url = request.RequestUri!.AbsoluteUri;
            requests.Add(url);
            if (url == UpdateService.ApiUrl) return Data(Release(oldRepo));
            if (url == newApi) return Data(Release(newRepo, prerelease, mixed ? oldRepo : null));
            if (url == AssetPath(newRepo, UpdateSignature.SumsName(tag))) return Data(sums);
            if (url == AssetPath(newRepo, UpdateSignature.SignatureName(tag))) return Data(invalid ? "invalid"u8.ToArray() : sig);
            if (url == AssetPath(newRepo, name) || url == AssetPath(newRepo, portable)) return Data(inert);
            throw new InvalidOperationException("Unexpected request: " + url);
        }));
        UpdateService Service(UpdateFeedMode mode) => new(http, mode) { SigningKey = TestSigning.PublicKey };
        var before = await Service(UpdateFeedMode.Legacy).CheckAsync(false, default);
        check(before is { Signed: true, ManualMigration: false } && requests.SequenceEqual(new[] { UpdateService.ApiUrl }),
            "Legacy build continues to query the old feed only");
        requests.Clear();
        var bridge = Service(UpdateFeedMode.Bridge);
        var handoff = (await bridge.CheckAsync(false, default))!;
        check(handoff.ManualMigration && requests.SequenceEqual(new[] { newApi, AssetPath(newRepo, UpdateSignature.SumsName(tag)), AssetPath(newRepo, UpdateSignature.SignatureName(tag)) }),
            "Bridge verifies new-feed metadata and signature without downloading installer bytes");
        check(UpdateService.ManualMigrationPackage(handoff, installed: true)?.Url == AssetPath(newRepo, name),
            "Installed copy gets the exact verified browser Setup URL");
        check(UpdateService.ManualMigrationPackage(handoff, installed: false)?.Url == AssetPath(newRepo, portable),
            "Portable copy gets a ZIP, never the installer");
        Directory.CreateDirectory(folder);
        var count = requests.Count;
        try
        {
            await bridge.DownloadAsync(handoff, handoff.Assets[0], folder, default);
            throw new Exception("Manual-only release was accepted by the native downloader");
        }
        catch (InvalidDataException)
        {
            check(requests.Count == count && Directory.GetFiles(folder).Length == 0, "Manual handoff cannot invoke the native package downloader");
        }
        prerelease = true;
        check(await bridge.CheckAsync(true, default) is null, "Bridge never hands off to a tester prerelease");
        prerelease = false;
        mixed = true;
        try
        {
            await bridge.CheckAsync(false, default);
            throw new Exception("Mixed origins were accepted");
        }
        catch (InvalidDataException) { check(true, "Bridge refuses a mixed-origin checksum list"); }
        mixed = false;
        invalid = true;
        try
        {
            await bridge.CheckAsync(false, default);
            throw new Exception("Bad signature was accepted");
        }
        catch (InvalidDataException) { check(true, "Bridge refuses a bad signature"); }
        invalid = false;
        var org = Service(UpdateFeedMode.Organization);
        requests.Clear();
        var after = (await org.CheckAsync(false, default))!;
        check(after is { Signed: true, ManualMigration: false } && requests.SequenceEqual(new[] { newApi }) &&
              UpdateService.ManualMigrationPackage(after, installed: true) is null,
            "Organization build checks its own feed and resumes normal updates");
        var saved = await org.DownloadAsync(after, after.Assets.Single(a => a.Name == name), folder, default);
        check(File.ReadAllBytes(saved).SequenceEqual(inert), "Organization native download still enforces signed checksums");
        if (checkUi)
        {
            Avalonia.AppBuilder.Configure<LootDrop.App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var view = new MainWindow(new LocalLibraryService(Path.Combine(folder, "ui-library")), false,
                updateService: bridge);
            string? opened = null;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(MainWindow).GetProperty("InstalledCopyOverride", flags)!.SetValue(view, true);
            typeof(MainWindow).GetProperty("OpenUpdateAddressOverride", flags)!.SetValue(view, (Action<string>)(url => opened = url));
            view.Show();
            try
            {
                TestSigning.Wait(view.CheckForUpdatesAsync());
                Dispatcher.UIThread.RunJobs();
                var download = view.FindControl<Button>("DownloadUpdateButton")!;
                var install = view.FindControl<Button>("InstallUpdateButton")!;
                check(download.IsEnabled && !install.IsEnabled && opened == null &&
                      view.FindControl<TextBlock>("UpdateStatusText")!.Text!.Contains("Manual update required"),
                    "Settings offers a manual download and does not open the browser on check");
                download.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(opened == AssetPath(newRepo, name), "The Settings button opens the exact official Setup URL");
            }
            finally { view.AllowExit(); view.Close(); }
        }

    }
}
