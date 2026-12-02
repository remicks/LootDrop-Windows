using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LootDrop.Services;

public sealed class FeedResult
{
    public string Name { get; set; } = "";
    public bool Ok { get; set; }
    public int Offers { get; set; }
    public string Error { get; set; } = "";
}

public sealed class RefreshActivity
{
    public DateTime StartedUtc { get; set; }
    public string Trigger { get; set; } = "";
    public int Offers { get; set; }
    public int NewOffers { get; set; }
    public List<FeedResult> Feeds { get; set; } = new();

    public string Summary
    {
        get
        {
            var feeds = string.Join(" · ", Feeds.Select(f => f.Ok ? $"{f.Name} {f.Offers}" : $"{f.Name} failed ({f.Error})"));
            var added = NewOffers > 0 ? $" · {NewOffers} new" : "";
            return $"{StartedUtc.ToLocalTime():g} · {Trigger} · {Offers} offers{added} · {feeds}";
        }
    }
}

/// <summary>A small local history of refreshes and which feeds worked (ported from RMPCS's activity log).</summary>
public sealed class ActivityLogService
{
    public const int MaxEntries = 100;
    public const int MaxBytes = 512 * 1024;
    private readonly string _path;
    public ActivityLogService(string dataDirectory) => _path = Path.Combine(dataDirectory, "refresh-activity.json");

    public IReadOnlyList<RefreshActivity> Load()
    {
        try
        {
            if (!File.Exists(_path)) return Array.Empty<RefreshActivity>();
            var bytes = SafeLocalFiles.Read(_path, MaxBytes);
            var entries = JsonSerializer.Deserialize<List<RefreshActivity>>(bytes) ?? new();
            return entries.Where(e => e?.Feeds != null && e.Trigger != null && e.Trigger.Length <= 32 && e.Feeds.Count <= 16 &&
                    e.Feeds.All(f => f?.Name != null && f.Name.Length <= 64 && f.Error != null && f.Error.Length <= 128))
                .OrderByDescending(e => e.StartedUtc).Take(MaxEntries).ToArray();
        }
        catch (Exception) { return Array.Empty<RefreshActivity>(); } // An unreadable log is simply started again.
    }

    public void Add(RefreshActivity entry)
    {
        var entries = Load().Prepend(entry).Take(MaxEntries).ToList();
        Write(entries);
    }

    public void Clear() => Write(new List<RefreshActivity>());

    private void Write(List<RefreshActivity> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entries));
        File.Move(temp, _path, overwrite: true);
    }
}
