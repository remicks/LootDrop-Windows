using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LootDrop.Services;

/// <summary>A game a launcher reports as installed. LootDrop starts it only through that launcher's own link.</summary>
public sealed record InstalledGame(string Launcher, string Name, string Id, Uri PlayUri)
{
    public string ActionLabel => Launcher == "GOG Galaxy" ? "Open in GOG Galaxy" : "▶ Play";
    public string ActionHint => Launcher == "GOG Galaxy"
        ? "Opens this game in GOG Galaxy, where you press Play."
        : $"Asks {Launcher} to start this game. LootDrop never runs game files itself.";
}

/// <summary>Where the launchers keep their install lists. Tests point these at fixture folders.</summary>
public sealed record LauncherSources(string? SteamPath, string? EpicManifests,
    IReadOnlyList<(string Id, string Name, string DependsOn)> GogGames, IReadOnlyList<(string Id, string InstallDir)> UbisoftInstalls);

/// <summary>
/// Reads which games Steam, Epic Games, GOG Galaxy and Ubisoft Connect have installed, from their own local
/// manifests and registry entries. Read-only: nothing is changed, run or sent anywhere. Launch links are built
/// only from validated IDs, so a manifest can't point LootDrop at a program or web address.
/// </summary>
public static class LauncherLibrary
{
    private const int MaxFiles = 2000;
    private const int MaxFileBytes = 1024 * 1024;
    private static readonly Regex Digits = new("^[0-9]{1,12}$", RegexOptions.CultureInvariant);
    private static readonly Regex Token = new("^[A-Za-z0-9_.-]{1,128}$", RegexOptions.CultureInvariant);

    public static LauncherSources WindowsSources()
    {
        string? steam = null, epic = null;
        var gog = new List<(string, string, string)>(); var ubisoft = new List<(string, string)>();
        if (!OperatingSystem.IsWindows()) return new(null, null, gog, ubisoft);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            steam = key?.GetValue("SteamPath") as string;
        }
        catch (Exception) { }
        try
        {
            var data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (data.Length > 0) epic = Path.Combine(data, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        }
        catch (Exception) { }
        try
        {
            using var games = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            foreach (var id in games?.GetSubKeyNames().Take(MaxFiles) ?? Array.Empty<string>())
            {
                using var game = games!.OpenSubKey(id);
                gog.Add((game?.GetValue("gameID") as string ?? id, game?.GetValue("gameName") as string ?? "", game?.GetValue("dependsOn") as string ?? ""));
            }
        }
        catch (Exception) { }
        try
        {
            using var installs = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            foreach (var id in installs?.GetSubKeyNames().Take(MaxFiles) ?? Array.Empty<string>())
            {
                using var install = installs!.OpenSubKey(id);
                ubisoft.Add((id, install?.GetValue("InstallDir") as string ?? ""));
            }
        }
        catch (Exception) { }
        return new(steam, epic, gog, ubisoft);
    }

    /// <summary>Every installed game found. Problems with one launcher never stop the others.</summary>
    public static IReadOnlyList<InstalledGame> Scan(LauncherSources sources)
    {
        var found = new List<InstalledGame>();
        try { found.AddRange(ScanSteam(sources.SteamPath)); } catch (Exception) { }
        try { found.AddRange(ScanEpic(sources.EpicManifests)); } catch (Exception) { }
        try { found.AddRange(sources.GogGames.Where(g => g.DependsOn.Length == 0).Select(g => Gog(g.Id, g.Name)).OfType<InstalledGame>()); } catch (Exception) { }
        try { found.AddRange(sources.UbisoftInstalls.Select(u => Ubisoft(u.Id, u.InstallDir)).OfType<InstalledGame>()); } catch (Exception) { }
        return found;
    }

    private static IEnumerable<InstalledGame> ScanSteam(string? steamPath)
    {
        if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath)) yield break;
        var libraries = new List<string> { steamPath };
        var folders = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(folders)) libraries.AddRange(LibraryPaths(ReadText(folders)));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase).Take(64))
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf").Take(MaxFiles))
                if (SteamGame(ReadText(file)) is { } game && seen.Add(game.Id)) yield return game;
        }
    }

    private static IEnumerable<InstalledGame> ScanEpic(string? manifests)
    {
        if (string.IsNullOrWhiteSpace(manifests) || !Directory.Exists(manifests)) yield break;
        foreach (var file in Directory.EnumerateFiles(manifests, "*.item").Take(MaxFiles))
            if (EpicGame(ReadText(file)) is { } game) yield return game;
    }

    private static string ReadText(string path)
    {
        var info = new FileInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > MaxFileBytes) return "";
        return File.ReadAllText(path);
    }

    /// <summary>The "path" entries of Steam's libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> LibraryPaths(string vdf) =>
        Regex.Matches(vdf ?? "", "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.){1,400})\"", RegexOptions.CultureInvariant)
            .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).Where(p => p.Length > 0).Take(64).ToArray();

    private static string? Value(string text, string key)
    {
        var m = Regex.Match(text ?? "", "\"" + key + "\"\\s+\"((?:[^\"\\\\]|\\\\.){0,400})\"", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\\"", "\"") : null;
    }

    /// <summary>An appmanifest_*.acf that Steam marks fully installed (StateFlags bit 4).</summary>
    public static InstalledGame? SteamGame(string acf)
    {
        var id = Value(acf, "appid"); var name = Value(acf, "name");
        if (id == null || !Digits.IsMatch(id) || string.IsNullOrWhiteSpace(name)) return null;
        if (!int.TryParse(Value(acf, "StateFlags"), out var flags) || (flags & 4) == 0) return null;
        return new("Steam", Clean(name), id, new Uri("steam://rungameid/" + id));
    }

    /// <summary>An Epic .item manifest for a complete install of a base game.</summary>
    public static InstalledGame? EpicGame(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string S(string p) => root.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) return null;
            string app = S("AppName"), ns = S("CatalogNamespace"), item = S("CatalogItemId"), main = S("MainGameAppName"), name = S("DisplayName");
            if (main.Length > 0 && main != app) return null; // DLC and add-ons
            if (!Token.IsMatch(app) || !Token.IsMatch(ns) || !Token.IsMatch(item) || string.IsNullOrWhiteSpace(name)) return null;
            return new("Epic Games", Clean(name), app,
                new Uri($"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true"));
        }
        catch (JsonException) { return null; }
    }

    public static InstalledGame? Gog(string id, string name) =>
        Digits.IsMatch(id ?? "") && !string.IsNullOrWhiteSpace(name) ? new("GOG Galaxy", Clean(name), id!, new Uri("goggalaxy://openGameView/" + id)) : null;

    /// <summary>Ubisoft Connect lists only an install folder, so the folder name stands in for the title.</summary>
    public static InstalledGame? Ubisoft(string id, string installDir)
    {
        if (!Digits.IsMatch(id ?? "") || string.IsNullOrWhiteSpace(installDir)) return null;
        var folder = Path.GetFileName(installDir.Replace('/', '\\').TrimEnd('\\'));
        return folder.Length == 0 ? null : new("Ubisoft Connect", Clean(folder), id!, new Uri($"uplay://launch/{id}/0"));
    }

    private static string Clean(string name) => GameInfoService.Plain(name, 200);

    /// <summary>Spacing, case and symbols are ignored, so "RidersRepublic" matches "Riders Republic".</summary>
    public static string MatchKey(string title) => GameInfoService.Normalize(GameInfoService.CleanTitle(title)).Replace(" ", "");

    /// <summary>
    /// The installed copy of a claimed game: the exact Steam app from a Steam claim link, otherwise an exact
    /// name match, preferring the launcher of the store the offer came from.
    /// </summary>
    public static ILookup<string, InstalledGame> Index(IEnumerable<InstalledGame> installed) => installed.ToLookup(g => MatchKey(g.Name), StringComparer.Ordinal);

    public static InstalledGame? Match(IReadOnlyList<InstalledGame> installed, string title, string claimUrl, string storeName) =>
        Match(installed, Index(installed), title, claimUrl, storeName);

    public static InstalledGame? Match(IReadOnlyList<InstalledGame> installed, ILookup<string, InstalledGame> index, string title, string claimUrl, string storeName)
    {
        if (GameInfoService.AppIdFromUrl(claimUrl) is { } appId)
            return installed.FirstOrDefault(g => g.Launcher == "Steam" && g.Id == appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var key = MatchKey(title);
        if (key.Length == 0) return null;
        var matches = index[key].ToList();
        var launcher = storeName switch { "Steam" => "Steam", "Epic Games" => "Epic Games", "GOG" => "GOG Galaxy", "Ubisoft" => "Ubisoft Connect", _ => "" };
        return matches.FirstOrDefault(g => g.Launcher == launcher) ?? matches.FirstOrDefault();
    }

    /// <summary>Steam's install dialog for a claimed Steam game that isn't installed yet.</summary>
    public static Uri? SteamInstallUri(string claimUrl) =>
        GameInfoService.AppIdFromUrl(claimUrl) is { } id ? new Uri("steam://install/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)) : null;

    /// <summary>Only these launcher links are ever started.</summary>
    public static bool IsLaunchUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("steam" or "com.epicgames.launcher" or "goggalaxy" or "uplay")) return false;
        var text = uri.OriginalString;
        if (text.Length > 400 || text.Any(c => char.IsControl(c) || c is ' ' or '"' or '\\' or '|' or '<' or '>' or '^' or '`')) return false;
        return uri.Scheme == "com.epicgames.launcher" || !text.Contains('&');
    }
}
