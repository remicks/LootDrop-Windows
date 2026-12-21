using System.Collections.Generic;
using System.Linq;

namespace LootDrop.Services;

public sealed record FilterPreset(string Name, List<string> Platforms, List<string> Stores, int SortIndex)
{
    public static bool ValidName(string? name) =>
        name is { Length: > 0 and <= 32 } && name == name.Trim() && !name.Any(char.IsControl);
    public static bool KnownPlatform(string? value) => value is "PC" or "Android" or "PlayStation" or "Xbox" or "iOS";
    public static bool KnownStore(string? value) =>
        value is "Epic Games" or "Steam" or "DRM-Free" or "GOG" or "Itch.io" or "Ubisoft" or "CheapShark";
    public override string ToString() => Name;
}
