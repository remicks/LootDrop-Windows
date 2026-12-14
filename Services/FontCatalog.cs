using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace LootDrop.Services;

public sealed record AppFontChoice(string Key, string Name, string Description, string FamilyName, string Resource, string? LicenseStem = null)
{
    public FontFamily Family => new(Resource);
}

public static class FontCatalog
{
    // Only these bundled resources and the fixed Windows system font can be selected.
    public static IReadOnlyList<AppFontChoice> Choices { get; } = Array.AsReadOnly(new[]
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
        new AppFontChoice("inter", "Inter", "Existing LootDrop font", "Inter", "avares://Avalonia.Fonts.Inter/Assets#Inter", "Inter")
    });
    public static bool IsValid(string? key) => Choices.Any(c => c.Key == key);
    public static AppFontChoice Resolve(string? key) => Choices.FirstOrDefault(c => c.Key == key) ?? Choices.Single(c => c.Key == "outfit");
}
