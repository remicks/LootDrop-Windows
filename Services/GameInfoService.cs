using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LootDrop.Models;

namespace LootDrop.Services;

/// <summary>Store facts about a game, shown in Details. Never used to judge whether an offer is free.</summary>
public sealed record GameInfo(int AppId, string Name, string Summary, string Genres, string Released, string Developers,
    int? Metacritic, int Recommendations, bool FromClaimLink)
{
    public string MetaLine => string.Join(" · ", new[] { Genres, Released.Length > 0 ? "Released " + Released : "", Developers }.Where(s => s.Length > 0));
    public string ScoreLine
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (Metacritic is > 0) parts.Add($"Metacritic {Metacritic}");
            if (Recommendations > 0) parts.Add(Recommendations.ToString("N0", CultureInfo.CurrentCulture) + " Steam recommendations");
            return parts.Count == 0 ? "No review score listed on Steam" : string.Join(" · ", parts);
        }
    }
    public string MatchNote => FromClaimLink ? "From the Steam page in this offer's claim link."
        : "Matched on Steam by exact name. Editions and platforms can differ from this giveaway.";
}

/// <summary>
/// Looks a game up on Steam's public store data (no account or key). The app ID comes from the claim link when
/// it has one; otherwise only an exact normalized name match is accepted, never a "close enough" result.
/// Only store.steampowered.com is contacted and results are kept in memory for six hours.
/// </summary>
public sealed class GameInfoService
{
    public const int MaxResponseBytes = 2 * 1024 * 1024;
    private static readonly HttpClient Http = SafeHttp.CreateClient();
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(6);
    private readonly Func<string, CancellationToken, Task<byte[]>> _get;
    private readonly ConcurrentDictionary<string, (DateTime At, GameInfo? Info)> _cache = new(StringComparer.Ordinal);

    public GameInfoService(Func<string, CancellationToken, Task<byte[]>>? get = null)
    {
        _get = get ?? ((url, token) => SafeHttp.GetBytesAsync(Http, url, MaxResponseBytes, token));
    }

    public async Task<GameInfo?> LookupAsync(GameOffer offer, CancellationToken token)
    {
        var fromLink = AppIdFromUrl(offer.ClaimUrl);
        var name = CleanTitle(offer.Title);
        var key = fromLink is { } id ? "app:" + id : "name:" + Normalize(name);
        if (key == "name:") return null;
        if (_cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < CacheTime) return hit.Info;

        var appId = fromLink;
        if (appId == null)
        {
            var search = await _get(SearchUrl(name), token).ConfigureAwait(false);
            appId = PickExactMatch(search, name);
        }
        GameInfo? info = null;
        if (appId is { } found)
            info = ParseDetails(await _get(DetailsUrl(found), token).ConfigureAwait(false), found, fromLink != null);
        _cache[key] = (DateTime.UtcNow, info);
        return info;
    }

    public static string SearchUrl(string name) =>
        "https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(name) + "&l=english&cc=US";
    public static string DetailsUrl(int appId) =>
        "https://store.steampowered.com/api/appdetails?appids=" + appId.ToString(CultureInfo.InvariantCulture) + "&cc=us&l=en";

    /// <summary>Removes giveaway wording such as "(Steam) Key Giveaway" so the name matches the store.</summary>
    public static string CleanTitle(string title)
    {
        var text = (title ?? "").Trim();
        if (text.Length > 512) text = text[..512];
        text = Regex.Replace(text, @"\s+(?:key\s+)?giveaway\s*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"\s*\([^()]{1,40}\)\s*$", "", RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"\s+(?:key|steam key)\s*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static string Normalize(string title)
    {
        string text;
        var raw = (title ?? "").Replace("™", "").Replace("®", "").Replace("©", "");
        try { text = raw.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { text = raw; }
        text = text.ToLowerInvariant().Replace("&", " and ");
        return Regex.Replace(text, "[^a-z0-9]+", " ", RegexOptions.CultureInvariant).Trim();
    }

    public static int? AppIdFromUrl(string url)
    {
        if (!UrlSafety.TryHttps(url, out var uri) || !uri.IdnHost.Equals("store.steampowered.com", StringComparison.OrdinalIgnoreCase)) return null;
        var match = Regex.Match(uri.AbsolutePath, @"^/app/([0-9]{1,9})(?:/|$)", RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }

    /// <summary>The single Steam app whose normalized name equals the title; null when none or several do.</summary>
    public static int? PickExactMatch(byte[] json, string title)
    {
        var wanted = Normalize(title);
        if (wanted.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
            var ids = items.EnumerateArray()
                .Where(i => i.ValueKind == JsonValueKind.Object && Text(i, "type") == "app" && Normalize(Text(i, "name")) == wanted)
                .Select(i => i.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var n) && n > 0 ? n : 0)
                .Where(n => n > 0).Distinct().Take(2).ToList();
            return ids.Count == 1 ? ids[0] : null;
        }
        catch (JsonException) { return null; }
    }

    public static GameInfo? ParseDetails(byte[] json, int appId, bool fromLink)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(appId.ToString(CultureInfo.InvariantCulture), out var root) ||
                !root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
            var name = Plain(Text(data, "name"), 200);
            if (name.Length == 0) return null;
            var genres = data.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array
                ? string.Join(", ", g.EnumerateArray().Select(x => Plain(Text(x, "description"), 40)).Where(s => s.Length > 0).Take(4)) : "";
            var released = data.TryGetProperty("release_date", out var r) ? Plain(Text(r, "date"), 40) : "";
            var developers = data.TryGetProperty("developers", out var d) && d.ValueKind == JsonValueKind.Array
                ? string.Join(", ", d.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => Plain(x.GetString(), 60)).Where(s => s.Length > 0).Take(2)) : "";
            int? metacritic = data.TryGetProperty("metacritic", out var m) && m.TryGetProperty("score", out var s) &&
                s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var score) && score is > 0 and <= 100 ? score : null;
            var recommendations = data.TryGetProperty("recommendations", out var rec) && rec.TryGetProperty("total", out var t) &&
                t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var total) && total > 0 ? total : 0;
            return new GameInfo(appId, name, Plain(Text(data, "short_description"), 600), genres, released, developers, metacritic, recommendations, fromLink);
        }
        catch (JsonException) { return null; }
    }

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>Store text as plain words: tags removed, entities decoded, control characters dropped, length capped.</summary>
    public static string Plain(string? value, int max)
    {
        var text = WebUtility.HtmlDecode(Regex.Replace(value ?? "", "<[^>]*>", " ", RegexOptions.CultureInvariant));
        text = new string(text.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray());
        text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > max ? text[..(max - 1)].TrimEnd() + "…" : text;
    }
}
