using System;
using System.IO;
using System.Text.Json;

namespace LootDrop.Services;

/// <summary>Portable accent only. Never deserialize a palette as application preferences.</summary>
public static class FamilyPalette
{
    public const int MaximumBytes = 4096;
    public static string Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaximumBytes) throw new InvalidDataException("Palette must be between 1 and 4096 bytes.");
        if (bytes.Span.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected a palette object.");
        var seen = 0;
        string? accent = null;
        foreach (var field in document.RootElement.EnumerateObject())
        {
            var bit = field.Name switch { "format" => 1, "version" => 2, "accent" => 4, _ => 0 };
            if (bit == 0 || (seen & bit) != 0) throw new InvalidDataException("Palette has an unknown or repeated field.");
            seen |= bit;
            if (bit == 1 && (field.Value.ValueKind != JsonValueKind.String || field.Value.GetString() != "family-palette"))
                throw new InvalidDataException("Unknown palette format.");
            if (bit == 2 && (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out var version) || version != 1))
                throw new InvalidDataException("Unsupported palette version.");
            if (bit == 4)
            {
                accent = field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString() : null;
                if (!IsAccent(accent)) throw new InvalidDataException("Accent must be #RRGGBB.");
            }
        }
        if (seen != 7 || accent == null) throw new InvalidDataException("Palette must contain format, version and accent.");
        return accent.ToUpperInvariant();
    }

    public static byte[] Write(string accent)
    {
        if (!IsAccent(accent)) throw new InvalidDataException("Accent must be #RRGGBB.");
        return JsonSerializer.SerializeToUtf8Bytes(new { format = "family-palette", version = 1, accent = accent.ToUpperInvariant() });
    }

    private static bool IsAccent(string? accent)
    {
        if (accent?.Length != 7 || accent[0] != '#') return false;
        foreach (var ch in accent.AsSpan(1))
            if (ch is not (>= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')) return false;
        return true;
    }
}
