using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using SuiteAppearance;

namespace LootDrop.Services;

public sealed record AppFontChoice(string Key, string Name, string Description, string FamilyName, string Resource, string? LicenseStem = null)
{
    public FontFamily Family => new(Resource);
}

public static class FontCatalog
{
    // Only these bundled resources and the fixed Windows system font can be selected.
    private static readonly AppFontChoice[] Existing = new[]
    {
        new AppFontChoice("barlow", "Barlow", "Shared offline typeface", "Barlow", "avares://LootDrop/Assets/Fonts#Barlow", "Barlow"),
        new AppFontChoice("rajdhani", "Rajdhani", "Shared offline typeface", "Rajdhani", "avares://LootDrop/Assets/Fonts#Rajdhani", "Rajdhani"),
        new AppFontChoice("atkinson", "Atkinson Hyperlegible", "Shared offline typeface", "Atkinson Hyperlegible", "avares://LootDrop/Assets/Fonts#Atkinson Hyperlegible", "AtkinsonHyperlegible"),
        new AppFontChoice("lato", "Lato", "Shared offline typeface", "Lato", "avares://LootDrop/Assets/Fonts#Lato", "Lato"),
        new AppFontChoice("poppins", "Poppins", "Shared offline typeface", "Poppins", "avares://LootDrop/Assets/Fonts#Poppins", "Poppins"),
        new AppFontChoice("hind", "Hind", "Shared offline typeface", "Hind", "avares://LootDrop/Assets/Fonts#Hind", "Hind"),
        new AppFontChoice("pt-sans", "PT Sans", "Shared offline typeface", "PT Sans", "avares://LootDrop/Assets/Fonts#PT Sans", "PTSans"),
        new AppFontChoice("oxygen", "Oxygen", "Shared offline typeface", "Oxygen", "avares://LootDrop/Assets/Fonts#Oxygen", "Oxygen"),
        new AppFontChoice("outfit", "Outfit", "Default interface font", "Outfit", "avares://LootDrop/Assets/Fonts#Outfit", "Outfit"),
        new AppFontChoice("sora", "Sora", "Shared offline typeface", "Sora", "avares://LootDrop/Assets/Fonts#Sora", "Sora"),
        new AppFontChoice("plex", "IBM Plex Sans", "Shared offline typeface", "IBM Plex Sans", "avares://LootDrop/Assets/Fonts#IBM Plex Sans", "IBMPlexSans"),
        new AppFontChoice("source", "Source Sans 3", "Shared offline typeface", "Source Sans 3", "avares://LootDrop/Assets/Fonts#Source Sans 3", "SourceSans3"),
        new AppFontChoice("montserrat", "Montserrat", "Shared offline typeface", "Montserrat", "avares://LootDrop/Assets/Fonts#Montserrat", "Montserrat"),
        new AppFontChoice("space", "Space Grotesk", "Shared offline typeface", "Space Grotesk", "avares://LootDrop/Assets/Fonts#Space Grotesk", "SpaceGrotesk"),
        new AppFontChoice("system", "Windows system font", "Uses the Windows interface font", "Segoe UI", "Segoe UI"),
        new AppFontChoice("inter", "Inter", "Existing LootDrop font", "Inter", "avares://LootDrop/Assets/Fonts#Inter", "Inter")
    };
    private static readonly IReadOnlyDictionary<string, (string Key, string Stem)> DisplayFonts =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["Bowlby One"] = ("bowlby-one", "BowlbyOne"),
            ["Rubik Mono One"] = ("rubik-mono-one", "RubikMonoOne"),
            ["Bungee"] = ("bungee", "Bungee"),
            ["Chicle"] = ("chicle", "Chicle"),
            ["Shrikhand"] = ("shrikhand", "Shrikhand")
        };

    public static IReadOnlyList<AppFontChoice> Choices { get; } = Array.AsReadOnly(
        SuiteAppearanceCatalog.BundledFonts.Select(name =>
        {
            var saved = Existing.FirstOrDefault(font => font.Name == name);
            if (saved != null) return saved;
            var (key, stem) = DisplayFonts[name];
            return new AppFontChoice(key, name, "Shared offline display typeface", name, $"avares://LootDrop/Assets/Fonts#{name}", stem);
        }).Concat(SuiteAppearanceCatalog.WindowsFonts.Select(name =>
        {
            if (name == "Windows system") return Existing.Single(font => font.Key == "system") with { Name = name };
            var key = name.ToLowerInvariant().Replace(' ', '-');
            return new AppFontChoice(key, name, "Uses the installed Windows family with a Segoe UI fallback",
                name, name == "Segoe UI" ? name : name + ", Segoe UI");
        })).ToArray());

    public static bool IsDisplayFont(string name) => DisplayFonts.ContainsKey(name);
    public static bool IsValid(string? key) => Choices.Any(c => c.Key == key);
    public static AppFontChoice Resolve(string? key) => Choices.FirstOrDefault(c => c.Key == key) ?? Choices.Single(c => c.Key == "outfit");
}
