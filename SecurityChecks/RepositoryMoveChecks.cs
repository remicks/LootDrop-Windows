using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LootDrop.Services;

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

    internal static async Task Run(Action<bool, string> check, string folder)
    {
        const string tag = "v1.0.5";
        const string name = "LootDrop-v2-1.0.5-Setup.exe";
        const string oldRepo = UpdateService.Repository;
        const string newRepo = UpdateService.OrganizationRepository;
        const string newApi = "https://api.github.com/repos/" + newRepo + "/releases?per_page=100";
        var inert = "not an installer"u8.ToArray();
        var sha = Convert.ToHexString(SHA256.HashData(inert)).ToLowerInvariant();
        var sums = TestSigning.SumsFor((name, sha));
        TestSigning.Assets(tag, sums);
        static string Root(string repo) => "https://github.com/" + repo + "/releases";
        object Asset(string repo, string file) => new {
            name = file, state = "uploaded", size = inert.Length, digest = "sha256:" + sha,
            browser_download_url = Root(repo) + "/download/" + tag + "/" + file
        };
        byte[] Release(string repo, string? sumRepo = null) => JsonSerializer.SerializeToUtf8Bytes(new[] {
            new { tag_name = tag, draft = false, prerelease = false, html_url = Root(repo) + "/tag/" + tag,
                assets = new[] { Asset(repo, name), Asset(sumRepo ?? repo, UpdateSignature.SumsName(tag)),
                    Asset(repo, UpdateSignature.SignatureName(tag)) } }
        });
        static HttpResponseMessage Data(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        var requests = new List<string>();
        bool moved = false, mixed = false;
        using var http = new HttpClient(new Fixture(request => {
            var url = request.RequestUri!.AbsoluteUri;
            requests.Add(url);
            if (url == UpdateService.ApiUrl)
            {
                if (!moved) return Data(Release(oldRepo));
                var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                redirect.Headers.Location = new Uri("https://api.github.com/repositories/12345/releases?per_page=100");
                return redirect;
            }
            if (url == newApi) return Data(Release(newRepo, mixed ? oldRepo : null));
            if (!url.StartsWith(Root(newRepo) + "/download/" + tag + "/", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected request: " + url);
            return TestSigning.Respond(request) ?? Data(inert);
        }));
        var service = TestSigning.Service(http);
        var before = await service.CheckAsync(false, default);
        check(before is { Signed: true } && requests.SequenceEqual(new[] { UpdateService.ApiUrl }),
            "Before transfer only the existing feed is queried");
        requests.Clear();
        moved = true;
        var after = (await service.CheckAsync(false, default))!;
        check(after.Signed && after.Assets.Count == 1 && requests.SequenceEqual(new[] { UpdateService.ApiUrl, newApi }),
            "After GitHub's permanent redirect only the pinned organization feed is used");
        check(UpdateService.SelectRelease(Release(newRepo), false) is null,
            "Legacy feed data cannot advertise another repository");
        Directory.CreateDirectory(folder);
        var saved = await service.DownloadAsync(after, after.Assets.Single(), folder, default);
        check(File.ReadAllBytes(saved).SequenceEqual(inert),
            "Organization package verifies using the unchanged signing namespace and release key");
        mixed = true;
        check((await service.CheckAsync(false, default)) is { Signed: false },
            "Mixed repository checksum metadata is not accepted");
        var beforeRefusal = requests.Count;
        try
        {
            await service.DownloadAsync(after with { SumsUrl = before!.SumsUrl }, after.Assets.Single(), folder, default);
            throw new Exception("Mixed release origin was accepted");
        }
        catch (InvalidDataException)
        {
            check(requests.Count == beforeRefusal, "Download rejects mixed repository metadata before making requests");
        }
    }
}
