using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LootDrop.Services;

public sealed record LookupSite(string Id, string Name, string Hint, string Host);

/// <summary>
/// "Look it up" buttons in Details. Every address is built here from a fixed site and the cleaned game name,
/// so nothing from a feed decides where the browser goes. LootDrop opens the page and reads nothing back.
/// </summary>
public static class GameLinks
{
    public static readonly IReadOnlyList<LookupSite> Sites = new LookupSite[]
    {
        new("steam", "Steam page", "Store page, screenshots and reviews", "store.steampowered.com"),
        new("pcgw", "PCGamingWiki", "Fixes, settings, performance and ultrawide support", "www.pcgamingwiki.com"),
        new("nexus", "Nexus Mods", "Search mods for this game", "www.nexusmods.com"),
        new("moddb", "ModDB", "Search mods, add-ons and total conversions", "www.moddb.com"),
        new("hltb", "HowLongToBeat", "How long the story and completionist runs take", "howlongtobeat.com"),
        new("steamdb", "SteamDB", "Price history and store data", "steamdb.info"),
        new("youtube", "Gameplay videos", "Search YouTube for gameplay", "www.youtube.com")
    };

    public static bool TryBuild(string siteId, string title, int? steamAppId, out Uri uri)
    {
        uri = null!;
        var name = GameInfoService.CleanTitle(title);
        if (name.Length == 0) return false;
        var q = Uri.EscapeDataString(name);
        var app = steamAppId is > 0 ? steamAppId.Value.ToString(CultureInfo.InvariantCulture) : null;
        var url = siteId switch
        {
            "steam" => app != null ? $"https://store.steampowered.com/app/{app}/" : $"https://store.steampowered.com/search/?term={q}",
            "pcgw" => app != null ? $"https://www.pcgamingwiki.com/api/appid.php?appid={app}" : $"https://www.pcgamingwiki.com/w/index.php?search={q}",
            "nexus" => $"https://www.nexusmods.com/search?keyword={q}",
            "moddb" => $"https://www.moddb.com/search?q={q}",
            "hltb" => $"https://howlongtobeat.com/?q={q}",
            "steamdb" => app != null ? $"https://steamdb.info/app/{app}/" : $"https://steamdb.info/search/?a=app&q={q}",
            "youtube" => $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(name + " gameplay")}",
            _ => null
        };
        var site = Sites.FirstOrDefault(s => s.Id == siteId);
        if (url == null || site == null || !UrlSafety.TryHttps(url, out var built) ||
            !built.IdnHost.Equals(site.Host, StringComparison.OrdinalIgnoreCase)) return false;
        uri = built;
        return true;
    }
}
