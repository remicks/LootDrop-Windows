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
        using var document = ParseDocument(bytes);
        RejectDuplicateProperties(document.RootElement);
        return ParseLibraryObject(document.RootElement);
    }
    private static JsonDocument ParseDocument(byte[] bytes)
    {
        // Stream deserialization in the legacy loader accepted a leading UTF-8 BOM.
        // Callers bound the complete original byte array before removing only that BOM.
        ReadOnlyMemory<byte> payload = bytes;
        if (bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf)
            payload = payload[3..];
        return JsonDocument.Parse(payload);
    }

    private static readonly Dictionary<string, string> KnownRootFields = typeof(LibraryState).GetProperties()
        .Where(p => p.Name != nameof(LibraryState.CompatibleFields))
        .ToDictionary(p => p.Name, p => p.Name, StringComparer.OrdinalIgnoreCase);

    // Legacy files written by LootDrop always include Games. Optional earlier preferences
    // may default; an unrelated JSON object or portable envelope must never become an empty library.
    private static LibraryState ParseLibraryObject(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("Games", out var games) || games.ValueKind != JsonValueKind.Array ||
            root.EnumerateObject().Any(p => p.Name.Equals("Format", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("Library", StringComparison.OrdinalIgnoreCase) ||
                (p.Name.Equals("Schema", StringComparison.OrdinalIgnoreCase) && p.Name != "Schema")) ||
            (root.TryGetProperty("Schema", out var schema) &&
                (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1)))
            throw new InvalidDataException("Unsupported or missing library format/schema.");
        // Case-variant known fields cannot round-trip as extension data: serialization would
        // emit the canonical field plus the alias, then our strict parser would reject it.
        if (root.EnumerateObject().Any(p => KnownRootFields.TryGetValue(p.Name, out var canonical) && p.Name != canonical))
            throw new InvalidDataException("Library field names must use their original spelling.");
        var state = root.Deserialize<LibraryState>() ?? throw new InvalidDataException("Invalid library.");
        LocalLibraryService.Validate(state);
        return state;
    }

    private static void RejectDuplicateProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate JSON property.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RejectDuplicateProperties(item);
    }

    public void WriteExport(string destination, byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Export exceeds 8 MiB.");
        var full = Path.GetFullPath(destination);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        // Block all managed files, including legacy names, backup destinations and linked ancestors.
        if (Path.GetFileName(full).Equals("library.json", StringComparison.OrdinalIgnoreCase) ||
            BackupName(Path.GetFileName(full)) ||
            new[] { Root, AppPaths.LocalDataRoot }.Any(root =>
                full.Equals(Path.GetFullPath(root), comparison) ||
                full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, comparison)))
            throw new IOException("Choose an export destination outside LootDrop's managed data.");
        if (OperatingSystem.IsWindows() && (full.StartsWith(@"\\", StringComparison.Ordinal) ||
            full.Substring(Path.GetPathRoot(full)!.Length).Contains(':')))
            throw new IOException("Choose a regular local export file.");
        void CheckDestination()
        {
            for (string? path = full; path != null; path = Path.GetDirectoryName(path))
            {
                if (Path.GetFileName(path).Equals(AppPaths.PortableFolderName, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose a destination outside portable data.");
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked export destinations are unsupported.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
        CheckDestination();
        // Do not replace arbitrary existing bytes (including a raw library under a path alias).
        // An existing export may be replaced only when its exact reviewed bytes are unchanged.
        var existing = File.Exists(full) ? SafeLocalFiles.Read(full, MaxBytes) : null;
        if (existing != null) ReadExport(existing);
        ReadExport(bytes);
        var folder = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(folder)) throw new IOException("Choose an existing export folder.");
        var temporary = Path.Combine(folder, ".lootdrop-export-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(true); }
            CheckDestination();
            if (existing == null)
                File.Move(temporary, full, overwrite: false);
            else
            {
                if (!File.Exists(full) || Hash(SafeLocalFiles.Read(full, MaxBytes)) != Hash(existing))
                    throw new IOException("Destination changed while preparing export. Choose it again.");
                File.Move(temporary, full, overwrite: true);
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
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
    public LibraryImportPreview PreviewExport(byte[] bytes) =>
        PreviewLibrary(JsonSerializer.SerializeToUtf8Bytes(ReadExport(bytes)));

    private static LibraryState ReadExport(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new IOException("Import exceeds 8 MiB.");
        using var document = ParseDocument(bytes);
        var root = document.RootElement;
        RejectDuplicateProperties(root);
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("Format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != "LootDrop-Version2-Library" ||
            !root.TryGetProperty("Schema", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1 ||
            !root.TryGetProperty("Library", out var libraryObject))
            throw new InvalidDataException("Only supported LootDrop version 2 exports can be imported.");
        return ParseLibraryObject(libraryObject);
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
