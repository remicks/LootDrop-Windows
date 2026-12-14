using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LootDrop.Services;

public sealed record LibraryBackup(string Name, DateTime CreatedUtc, long Size);
public sealed class LibraryImportPreview
{
    internal byte[] Data { get; }
    internal string BeforeHash { get; }
    public int GameCount { get; }
    public int ThemeCount { get; }
    public string Summary { get; }
    internal LibraryImportPreview(byte[] data, string hash, LibraryState state, string oldSummary)
    {
        Data = data.ToArray(); BeforeHash = hash; GameCount = state.Games.Count; ThemeCount = state.CustomThemes.Count;
        Summary = $"Incoming: {GameCount} saved offers, {ThemeCount} named themes.\n{oldSummary}\n\nThis replaces your saved collection and named themes. Current appearance, startup, updates and device preferences stay unchanged when readable. Incoming wallpapers are not applied. A safety snapshot is saved first. No links will open.";
    }
}
public sealed record LibraryRestoreResult(LibraryState State, LibraryRestoreUndo? Undo);
public sealed class LibraryRestoreUndo
{
    internal LibraryRestoreUndo(string name, string before, string after) => (Name, BeforeHash, AppliedHash) = (name, before, after);
    internal string Name { get; }
    internal string BeforeHash { get; }
    internal string AppliedHash { get; }
}

public sealed class LibraryExport
{
    public string Format { get; set; } = "LootDrop-Version2-Library";
    public int Schema { get; set; } = 1;
    public LibraryState Library { get; set; } = new();
}

public sealed class LibraryTransferService(LocalLibraryService library)
{
    public const int MaxBytes = 8 * 1024 * 1024;
    private string Root => library.DataDirectory;
    private string LibraryPath => Path.Combine(Root, "library.json");
    private string BackupDirectory => Path.Combine(Root, "Backups");
    private static bool BackupName(string name) => Regex.IsMatch(name, @"^(daily-[0-9]{8}|before-restore-[0-9]{8}T[0-9]{9}-[a-f0-9]{32})\.json$", RegexOptions.CultureInvariant);
    private void Check() => SafeLocalFiles.Check(Root, LibraryPath, BackupDirectory);
    private byte[]? Current()
    { Check(); return File.Exists(LibraryPath) ? SafeLocalFiles.Read(LibraryPath, MaxBytes) : null; }
    private static string Hash(byte[]? bytes) => bytes == null ? "missing" : Convert.ToHexString(SHA256.HashData(bytes));
    public static LibraryState Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Library exceeds 8 MiB.");
        var state = JsonSerializer.Deserialize<LibraryState>(bytes) ?? throw new InvalidDataException("Invalid library.");
        LocalLibraryService.Validate(state);
        if (state.Games.Select(OfferIdentity.Key).Distinct().Count() != state.Games.Count)
            throw new InvalidDataException("Duplicate provider offer identities in library.");
        return state;
    }
    public byte[] Export()
    {
        var current = Current();
        var state = current == null ? new LibraryState() : Parse(current);
        // Device settings and absolute wallpaper paths are not portable data.
        var portable = new LibraryState { Games = state.Games, CustomThemes = state.CustomThemes
            .Select(t => new CustomThemeRecord { Name = t.Name, Hex = t.Hex, BasePreset = t.BasePreset }).ToList() };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new LibraryExport { Library = portable }, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > MaxBytes) throw new IOException("Export exceeds 8 MiB.");
        return bytes;
    }
    public LibraryImportPreview PreviewExport(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Import exceeds 8 MiB.");
        var envelope = JsonSerializer.Deserialize<LibraryExport>(bytes) ?? throw new InvalidDataException("Invalid export.");
        // Missing format/schema must not be accepted through property initializer defaults.
        using var document = JsonDocument.Parse(bytes);
        if (!document.RootElement.TryGetProperty("Format", out var format) || format.GetString() != "LootDrop-Version2-Library" ||
            !document.RootElement.TryGetProperty("Schema", out var schema) || !schema.TryGetInt32(out var version) || version != 1 ||
            !document.RootElement.TryGetProperty("Library", out _) || envelope.Library == null)
            throw new InvalidDataException("Only supported LootDrop version 2 exports can be imported.");
        return PreviewLibrary(JsonSerializer.SerializeToUtf8Bytes(envelope.Library));
    }
    public LibraryImportPreview PreviewBackup(string name)
    {
        Check();
        if (!BackupName(name)) throw new InvalidDataException("Invalid backup name.");
        return PreviewLibrary(SafeLocalFiles.Read(Path.Combine(BackupDirectory, name), MaxBytes));
    }
    private LibraryImportPreview PreviewLibrary(byte[] bytes)
    {
        var state = Parse(bytes);
        var before = Current();
        var summary = DescribeChanges(new LibraryState(), state);
        if (before != null)
        {
            try { var old = Parse(before); summary = DescribeChanges(old, state); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            { summary = "Current library is unreadable; its original bytes will be backed up. Unreadable device settings cannot be recovered and will use defaults."; }
        }
        return new LibraryImportPreview(bytes, Hash(before), state, summary);
    }
    public LibraryState Apply(LibraryImportPreview preview) => ApplyWithUndo(preview).State;

    public LibraryRestoreResult ApplyWithUndo(LibraryImportPreview preview)
    {
        var incoming = Parse(preview.Data);
        var before = Current();
        if (Hash(before) != preview.BeforeHash) throw new IOException("Library changed since preview. Review the import again.");
        var state = new LibraryState();
        string? undoFile = null;
        if (before != null)
        {
            var stem = SafetyStem();
            try { state = Parse(before); undoFile = stem + ".json"; }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
            Backup(before, stem);
        }
        state.Games = incoming.Games;
        state.CustomThemes = incoming.CustomThemes.Select(t => new CustomThemeRecord { Name = t.Name, Hex = t.Hex, BasePreset = t.BasePreset }).ToList();
        // Never copy imported startup, renderer, wallpaper or other device preferences.
        if (Hash(Current()) != preview.BeforeHash) throw new IOException("Library changed while preparing restore. Review the import again.");
        var written = library.ReplaceReviewed(state);
        return new LibraryRestoreResult(state, undoFile == null ? null : new LibraryRestoreUndo(undoFile, Hash(before), Hash(written)));
    }

    private static string SafetyStem() => "before-restore-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff") + "-" + Guid.NewGuid().ToString("N");

    public LibraryState Undo(LibraryRestoreUndo undo)
    {
        var current = Current();
        if (current == null || Hash(current) != undo.AppliedHash)
            throw new IOException("The library has changed since this restore. Review a backup instead.");
        var previous = SafeLocalFiles.Read(Path.Combine(BackupDirectory, undo.Name), MaxBytes);
        if (Hash(previous) != undo.BeforeHash)
            throw new IOException("The safety snapshot no longer matches the reviewed restore.");
        var state = Parse(previous);
        Backup(current, SafetyStem()); // Keep the just-undone version recoverable too.
        if (Hash(Current()) != undo.AppliedHash) throw new IOException("The library changed while preparing undo.");
        library.ReplaceReviewed(state);
        return state;
    }

    private static string DescribeChanges(LibraryState old, LibraryState incoming)
    {
        var previous = old.Games.ToDictionary(OfferIdentity.Key);
        var next = incoming.Games.ToDictionary(OfferIdentity.Key);
        string Names(IEnumerable<SavedGame> items)
        {
            var names = items.Take(5).Select(g => new string(g.Title.Where(c => !char.IsControl(c)).Take(72).ToArray())).ToArray();
            return names.Length == 0 ? "" : " (" + string.Join(", ", names) + ")";
        }
        var added = next.Where(pair => !previous.ContainsKey(pair.Key)).Select(pair => pair.Value).ToArray();
        var removed = previous.Where(pair => !next.ContainsKey(pair.Key)).Select(pair => pair.Value).ToArray();
        string VisibleFields(SavedGame g) => JsonSerializer.Serialize(new { g.Title, g.Description, g.Platforms, g.ClaimUrl, g.Worth, g.ExpiresAtUtc, g.IsWishlisted, g.IsClaimed, g.IsReportedNotFree, g.PlayStatus });
        var changed = next.Where(pair => previous.TryGetValue(pair.Key, out var current) &&
            VisibleFields(pair.Value) != VisibleFields(current)).Select(pair => pair.Value).ToArray();
        string ThemeKey(CustomThemeRecord theme) => JsonSerializer.Serialize(new { theme.Name, theme.Hex, theme.BasePreset });
        var namedChanges = !old.CustomThemes.Select(ThemeKey).OrderBy(x => x, StringComparer.Ordinal)
            .SequenceEqual(incoming.CustomThemes.Select(ThemeKey).OrderBy(x => x, StringComparer.Ordinal)) ||
            old.CustomThemes.Any(t => !string.IsNullOrEmpty(t.BackgroundPath));
        return $"Offers added: {added.Length}{Names(added)}\nOffers removed: {removed.Length}{Names(removed)}\nOffers changed: {changed.Length}{Names(changed)}\nNamed themes: {(namedChanges ? "will change" : "no change")} ({old.CustomThemes.Count} → {incoming.CustomThemes.Count}).\nDevice preferences: unchanged (active appearance, startup, tray and updates).";
    }

    /// <summary>Today's daily snapshot (UTC date), whether or not it exists yet.</summary>
    internal static string DailyBackupPath(string root, DateTime utcNow) => Path.Combine(root, "Backups", DailyStem(utcNow) + ".json");
    private static string DailyStem(DateTime utcNow) => "daily-" + utcNow.ToString("yyyyMMdd");
    public void DailyBackup(byte[] current)
    {
        Parse(current); // Never turn a corrupt library into the only normal recovery snapshot.
        Backup(current, DailyStem(DateTime.UtcNow), skipExisting: true);
    }
    private void Backup(byte[] bytes, string stem, bool skipExisting = false)
    {
        Check(); Directory.CreateDirectory(BackupDirectory);
        var path = Path.Combine(BackupDirectory, stem + ".json");
        SafeLocalFiles.Check(path);
        if (skipExisting && File.Exists(path))
        {
            Parse(SafeLocalFiles.Read(path, MaxBytes));
            return;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(true); }
            File.Move(temporary, path, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        // Only direct, controlled backup names in this managed folder are eligible for retention cleanup.
        foreach (var old in Backups().Skip(20))
        {
            var oldPath = Path.Combine(BackupDirectory, old.Name);
            SafeLocalFiles.Check(oldPath); File.Delete(oldPath);
        }
    }
    public IReadOnlyList<LibraryBackup> Backups()
    {
        Check(); if (!Directory.Exists(BackupDirectory)) return Array.Empty<LibraryBackup>();
        return new DirectoryInfo(BackupDirectory).EnumerateFiles("*.json", SearchOption.TopDirectoryOnly)
            .Where(f => BackupName(f.Name) && (f.Attributes & FileAttributes.ReparsePoint) == 0)
            .OrderByDescending(f => f.CreationTimeUtc).ThenByDescending(f => f.Name)
            .Select(f => new LibraryBackup(f.Name, f.CreationTimeUtc, f.Length)).ToArray();
    }
}
