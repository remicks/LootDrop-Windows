using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LootDrop.Services;

public enum UpdateFeedMode { Legacy, Bridge, Organization }

public sealed record UpdateAsset(string Name, string Url, long Size, string Sha256);
public sealed record UpdateRelease(Version Version, string Tag, bool Prerelease, string Notes, string PageUrl, IReadOnlyList<UpdateAsset> Assets,
    string? SumsUrl = null, string? SignatureUrl = null)
{
    /// <summary>True when the release carries its signed checksum list, which downloads and installs require.</summary>
    public bool ManualMigration { get; internal init; }
    public bool Signed => SumsUrl != null && SignatureUrl != null;
}
public sealed class UpdateService
{
    public const string Repository = "remicks/LootDrop-Windows";
    public const string OrganizationRepository = "Degenerate-Apps/LootDrop-Windows";
    private const string OrganizationApiUrl = "https://api.github.com/repos/" + OrganizationRepository + "/releases?per_page=100";
    public const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    public const string ApiUrl = "https://api.github.com/repos/" + Repository + "/releases?per_page=100";
    public const long MaxDownloadBytes = 256L * 1024 * 1024;
    public static Version CurrentVersion => typeof(UpdateService).Assembly.GetName().Version ?? new Version(0,0,0,0);
    public static string CurrentVersionText => CurrentVersion.ToString(3);
    private static readonly HttpClient DefaultHttp = CreateHttp();
    private readonly HttpClient _http;
    private readonly UpdateFeedMode _feed;
    private static readonly UpdateFeedMode BuildFeed = typeof(UpdateService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == "LootDropUpdateFeed")?.Value switch
        {
            "Bridge" => UpdateFeedMode.Bridge,
            "Organization" => UpdateFeedMode.Organization,
            _ => UpdateFeedMode.Legacy
        };
    internal static UpdateFeedMode PackagedFeed => BuildFeed;
    internal bool IsMigrationBuild => _feed == UpdateFeedMode.Bridge;
    /// <summary>The public key release checksum lists must be signed with. The checks substitute a throwaway key.</summary>
    public string SigningKey { get; init; } = UpdateSignature.PublicKey;
    public UpdateService(HttpClient? http = null, UpdateFeedMode? feed = null)
    {
        _http = http ?? DefaultHttp;
        _feed = feed ?? BuildFeed;
    }
    private static HttpClient CreateHttp()
    {
        var http = SafeHttp.CreateClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LootDrop-Windows/" + CurrentVersionText);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
    public async Task<UpdateRelease?> CheckAsync(bool includePrereleases, CancellationToken token)
    {
        const int limit = 2 * 1024 * 1024;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        if (_feed != UpdateFeedMode.Legacy)
        {
            var moved = await SafeHttp.GetBytesAsync(_http, OrganizationApiUrl, limit, deadline.Token);
            var candidate = SelectRelease(moved, _feed == UpdateFeedMode.Organization && includePrereleases, OrganizationRepository);
            if (_feed == UpdateFeedMode.Organization || candidate is null || !IsNewer(candidate, CurrentVersion))
                return candidate;
            if (!candidate.Signed)
                throw new InvalidDataException("The migration installer has no signed checksums.");
            var signedList = await GetVerifiedChecksumsAsync(candidate, deadline.Token);
            var verified = candidate.Assets.Where(a => MatchesSignedChecksum(a, signedList)).ToArray();
            if (verified.Length == 0)
                throw new InvalidDataException("The migration package does not match its signed checksum.");
            return candidate with { Assets = verified, ManualMigration = true };
        }
        var bytes = await SafeHttp.GetBytesAsync(_http, ApiUrl, limit, deadline.Token);
        return SelectRelease(bytes, includePrereleases, Repository);
    }

    public static UpdateAsset? ManualMigrationPackage(UpdateRelease? release, bool installed)
    {
        if (release is not { ManualMigration: true, Prerelease: false } ||
            release.PageUrl != ReleaseRoot(OrganizationRepository) + "/tag/" + release.Tag)
            return null;
        var suffix = installed ? "-Setup.exe" : "-Portable-win-x64.zip";
        return release.Assets.SingleOrDefault(asset => asset.Name.EndsWith(suffix, StringComparison.Ordinal) &&
            ValidAsset(OrganizationRepository, release.Tag, asset.Name, asset.Url, asset.Size, "sha256:" + asset.Sha256));
    }

    public static string OfficialReleasePage(UpdateRelease release) =>
        (release.PageUrl == ReleaseRoot(OrganizationRepository) + "/tag/" + release.Tag
            ? ReleaseRoot(OrganizationRepository) : ReleasesUrl) + "/tag/" + release.Tag;

    public static bool IsNewer(UpdateRelease release, Version current) => Normalize(release.Version) > Normalize(current);
    // Release tags are three-part (Build-Tester-Releases only makes those), so a four-part tag can't be offered forever.
    private static Version Normalize(Version v) => ReleaseVersion.Normalize(v);
    public static UpdateRelease? SelectRelease(byte[] bytes, bool includePrereleases) =>
        SelectRelease(bytes, includePrereleases, Repository);

    private static string ReleaseRoot(string repository) => "https://github.com/" + repository + "/releases";
    private static string AssetRoot(string repository, string tag) => ReleaseRoot(repository) + "/download/" + tag + "/";

    private static UpdateRelease? SelectRelease(byte[] bytes, bool includePrereleases, string repository)
    {
        if(bytes.Length > 2 * 1024 * 1024) throw new InvalidDataException("Update metadata is too large.");
        using var doc=JsonDocument.Parse(bytes);
        if(doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid release response.");
        var candidates=new List<UpdateRelease>();
        foreach(var item in doc.RootElement.EnumerateArray().Take(100))
        {
            if(item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("draft",out var draft) || draft.ValueKind != JsonValueKind.False ||
                !item.TryGetProperty("prerelease",out var pre) || pre.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                (!includePrereleases && pre.GetBoolean())) continue;
            var tag=Text(item,"tag_name");
            if(!Regex.IsMatch(tag,@"^v?[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$",RegexOptions.CultureInvariant) ||
                !Version.TryParse(tag.TrimStart('v'),out var version)) continue;
            var page=ReleaseRoot(repository) + "/tag/" + tag;
            if(Text(item,"html_url") != page) continue;
            var assets=new List<UpdateAsset>();
            string? sumsUrl=null, signatureUrl=null;
            if(item.TryGetProperty("assets",out var all) && all.ValueKind==JsonValueKind.Array)
            foreach(var asset in all.EnumerateArray().Take(100))
            {
                if(asset.ValueKind!=JsonValueKind.Object) continue;
                var name=Text(asset,"name");var url=Text(asset,"browser_download_url");var digest=Text(asset,"digest");
                if(Text(asset,"state")=="uploaded" && url==AssetRoot(repository,tag)+name)
                {
                    if(name==UpdateSignature.SumsName(tag)) sumsUrl=url;
                    else if(name==UpdateSignature.SignatureName(tag)) signatureUrl=url;
                }
                if(Text(asset,"state")!="uploaded" || !asset.TryGetProperty("size",out var size) || !size.TryGetInt64(out var length) ||
                    !ValidAsset(repository,tag,name,url,length,digest)) continue;
                assets.Add(new(name,url,length,digest[7..].ToLowerInvariant()));
            }
            // Do not silently fall back to an older release when the newest release lacks valid packages.
            var notes=Text(item,"body"); if(notes.Length>16000) notes=notes[..16000]+"\n[Notes shortened; see release page.]";
            candidates.Add(new(version!,tag,pre.GetBoolean(),notes,page,assets.GroupBy(a=>a.Name).Where(g=>g.Count()==1).Select(g=>g.First()).ToArray(),sumsUrl,signatureUrl));
        }
        return candidates.OrderByDescending(r=>Normalize(r.Version)).FirstOrDefault();
    }
    private static string Text(JsonElement item,string name) => item.TryGetProperty(name,out var value) && value.ValueKind==JsonValueKind.String ? value.GetString() ?? "" : "";
    private static bool ValidAsset(string repository,string tag,string name,string url,long size,string digest)
    {
        var number=tag.TrimStart('v');
        return (name=="LootDrop-v2-"+number+"-Setup.exe" || name=="LootDrop-v2-"+number+"-Portable-win-x64.zip") &&
            url==AssetRoot(repository,tag)+name &&
            size>0 && size<=MaxDownloadBytes && Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$",RegexOptions.CultureInvariant);
    }
    public async Task<string> DownloadAsync(UpdateRelease release,UpdateAsset asset,string folder,CancellationToken token,IProgress<int>? progress=null)
    {
        var repository = release.PageUrl == ReleaseRoot(Repository) + "/tag/" + release.Tag ? Repository :
            release.PageUrl == ReleaseRoot(OrganizationRepository) + "/tag/" + release.Tag ? OrganizationRepository : null;
        if(release.ManualMigration || IsMigrationBuild || repository is null || !Regex.IsMatch(release.Tag,@"^v?[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$",RegexOptions.CultureInvariant) ||
            !Version.TryParse(release.Tag.TrimStart('v'),out var parsed) || Normalize(parsed)!=Normalize(release.Version) ||
            !release.Assets.Contains(asset) || !ValidAsset(repository,release.Tag,asset.Name,asset.Url,asset.Size,"sha256:"+asset.Sha256))
            throw new InvalidDataException("Unsupported release download.");
        var releaseAssets = AssetRoot(repository,release.Tag);
        if(!release.Signed || release.SumsUrl != releaseAssets + UpdateSignature.SumsName(release.Tag) ||
            release.SignatureUrl != releaseAssets + UpdateSignature.SignatureName(release.Tag)) throw new InvalidDataException("This release isn't signed for in-app updates, so LootDrop won't download it. Use the release page instead.");
        var fullFolder=Path.GetFullPath(folder);
        if(!Path.IsPathFullyQualified(folder) || fullFolder.StartsWith(@"\\",StringComparison.Ordinal) || fullFolder.StartsWith("//",StringComparison.Ordinal))
            throw new IOException("Choose a local drive folder, not a network or device path.");
        if(!Directory.Exists(folder)) throw new IOException("Choose an existing local folder.");
        var target=Path.Combine(Path.GetFullPath(folder),asset.Name);
        SafeLocalFiles.Check(folder,target);
        if(File.Exists(target)) throw new IOException("This package already exists in that folder. Choose another folder.");
        var temporary=target+"."+Guid.NewGuid().ToString("N")+".partial";
        var created=false;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(10));
        // The signed checksum list must vouch for this exact package before any of it is downloaded.
        var signedList=await GetVerifiedChecksumsAsync(release,deadline.Token);
        if(!MatchesSignedChecksum(asset,signedList))
            throw new InvalidDataException("The signed checksum list doesn't match GitHub's checksum for "+asset.Name+", so nothing was downloaded.");
        try
        {
            var uri=new Uri(asset.Url);
            for(var hop=0;hop<4;hop++)
            {
                if(!ValidDownloadHost(uri)) throw new InvalidDataException("Untrusted download redirect blocked.");
                using var response=await _http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    var location=response.Headers.Location ?? throw new InvalidDataException("Missing download redirect.");
                    uri=location.IsAbsoluteUri?location:new Uri(uri,location);continue;
                }
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength is long declared && declared!=asset.Size) throw new InvalidDataException("Unexpected package size.");
                await using var input=await response.Content.ReadAsStreamAsync(deadline.Token);
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long received=0;
                await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                {
                    created=true;var buffer=new byte[65536];int count;var percent=-1;
                    while((count=await input.ReadAsync(buffer,deadline.Token))!=0)
                    {
                        received+=count;if(received>asset.Size) throw new InvalidDataException("Package exceeded expected size.");
                        hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),deadline.Token);
                        var next=(int)(received*100/asset.Size);if(next!=percent){percent=next;progress?.Report(percent);}
                    }
                    await output.FlushAsync(deadline.Token);output.Flush(true);
                }
                if(received!=asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Package integrity check failed. Nothing was installed.");
                deadline.Token.ThrowIfCancellationRequested();SafeLocalFiles.Check(folder,target);
                File.Move(temporary,target,overwrite:false);created=false;return target;
            }
            throw new InvalidDataException("Too many download redirects.");
        }
        finally { if(created && File.Exists(temporary)) File.Delete(temporary); }
    }
    private async Task<string> GetVerifiedChecksumsAsync(UpdateRelease release, CancellationToken token)
    {
        var sums = await GetAssetBytesAsync(release.SumsUrl!, UpdateSignature.MaximumSumsBytes, token);
        var signature = await GetAssetBytesAsync(release.SignatureUrl!, UpdateSignature.MaximumBytes, token);
        if (!UpdateSignature.Verify(release.Tag, sums, System.Text.Encoding.ASCII.GetString(signature), SigningKey))
            throw new InvalidDataException("The checksum list isn't signed with the LootDrop release key.");
        return System.Text.Encoding.UTF8.GetString(sums);
    }

    private static bool MatchesSignedChecksum(UpdateAsset asset, string signedList)
    {
        var listed = Regex.Matches(signedList, @"(?m)^([a-fA-F0-9]{64})[ \t]+\*?" +
            Regex.Escape(asset.Name) + @"[ \t]*\r?$", RegexOptions.CultureInvariant);
        return listed.Count == 1 && listed[0].Groups[1].Value.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Small release files (checksum list, signature) through the same host and redirect rules as packages.</summary>
    private async Task<byte[]> GetAssetBytesAsync(string url,int limit,CancellationToken token)
    {
        var uri=new Uri(url);
        for(var hop=0;hop<4;hop++)
        {
            if(!ValidDownloadHost(uri)) throw new InvalidDataException("Untrusted download redirect blocked.");
            using var response=await _http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location=response.Headers.Location ?? throw new InvalidDataException("Missing download redirect.");
                uri=location.IsAbsoluteUri?location:new Uri(uri,location);continue;
            }
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>limit) throw new InvalidDataException("Release file exceeds its size limit.");
            await using var input=await response.Content.ReadAsStreamAsync(token);
            return await SafeHttp.ReadLimitedAsync(input,limit,token);
        }
        throw new InvalidDataException("Too many download redirects.");
    }
    private static bool ValidDownloadHost(Uri uri) => uri.Scheme=="https" && uri.Port==443 && uri.UserInfo.Length==0 && uri.Fragment.Length==0 &&
        (uri.IdnHost=="github.com" || uri.IdnHost=="release-assets.githubusercontent.com");
}
