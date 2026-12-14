using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LootDrop.Services;

namespace LootDrop.Views;

public partial class MainWindow
{
    private static FilePickerFileType PaletteFileType => new("Family palette") { Patterns = new[] { "*.palette.json" } };

    private async void ImportPalette_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Preview an accent palette",
                AllowMultiple = false,
                FileTypeFilter = new[] { PaletteFileType }
            });
            if (files.Count != 1) return;
            if (!files[0].Name.EndsWith(".palette.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .palette.json file.");
            await using var input = await files[0].OpenReadAsync();
            var bytes = await SafeHttp.ReadLimitedAsync(input, FamilyPalette.MaximumBytes, CancellationToken.None);
            PreviewAccent(FamilyPalette.Read(bytes));
            PaletteTransferStatus.Text = "Palette preview loaded. Nothing was saved. Save accent or Discard preview.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException)
        { PaletteTransferStatus.Text = "Could not import the palette. Choose a valid family palette (.palette.json, at most 4 KiB)."; }
    }

    private async void ExportPalette_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export the saved accent",
                SuggestedFileName = "LootDrop.palette.json",
                FileTypeChoices = new[] { PaletteFileType }
            });
            if (file == null) return;
            if (!file.Name.EndsWith(".palette.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use the .palette.json extension.");
            var hex = themeName == "Custom" ? customAccentHex : ThemePresets[themeName].Hex;
            var bytes = FamilyPalette.Write(hex);
            await using var output = await file.OpenWriteAsync();
            if (output.CanSeek) output.SetLength(0);
            await output.WriteAsync(bytes);
            PaletteTransferStatus.Text = "Saved accent exported. No other settings were included.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        { PaletteTransferStatus.Text = "Could not export the palette. Choose a writable .palette.json file."; }
    }
}
