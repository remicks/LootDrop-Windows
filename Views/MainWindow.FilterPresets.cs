using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;

namespace LootDrop.Views;

public partial class MainWindow
{
    private readonly List<FilterPreset> filterPresets = new();
    private bool loadingFilterPreset;
    private DispatcherTimer? filterSaveTimer;

    private void QueueFilterSave()
    {
        if (!_isReady) return;
        if (filterSaveTimer == null)
        {
            filterSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            filterSaveTimer.Tick += (_, _) => SaveLibrary();
        }
        filterSaveTimer.Stop();
        filterSaveTimer.Start();
    }

    private void ToggleFilterPresets_Click(object? sender, RoutedEventArgs e) =>
        FilterPresetPanel.IsVisible = !FilterPresetPanel.IsVisible;

    private void ShowFilterPresets(FilterPreset? select = null)
    {
        FilterPresetBox.ItemsSource = filterPresets.ToArray();
        FilterPresetBox.SelectedItem = select;
    }

    private void UseFilterPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (FilterPresetBox.SelectedItem is not FilterPreset preset) return;
        loadingFilterPreset = true;
        try
        {
            selectedPlatforms.Clear(); selectedPlatforms.UnionWith(preset.Platforms);
            selectedStores.Clear(); selectedStores.UnionWith(preset.Stores);
            SortBox.SelectedIndex = preset.SortIndex;
        }
        finally { loadingFilterPreset = false; }
        QueueFilterSave();
        ApplyFilters();
    }

    private void AddFilterPreset_Click(object? sender, RoutedEventArgs e) => EditFilterPreset(false);
    private void RenameFilterPreset_Click(object? sender, RoutedEventArgs e) => EditFilterPreset(true);

    private void EditFilterPreset(bool rename)
    {
        var old = rename ? FilterPresetBox.SelectedItem as FilterPreset : null;
        var name = FilterPresetName.Text?.Trim() ?? "";
        if (rename && old == null) { FilterPresetStatus.Text = "Choose a preset to rename."; return; }
        if (!FilterPreset.ValidName(name) || filterPresets.Any(p => !ReferenceEquals(p, old) &&
                p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { FilterPresetStatus.Text = "Enter a unique name, 1 to 32 characters."; return; }
        if (old == null && filterPresets.Count >= 24) { FilterPresetStatus.Text = "Delete a preset before adding another."; return; }
        var index = old == null ? filterPresets.Count : filterPresets.IndexOf(old);
        var next = old == null
            ? new FilterPreset(name, selectedPlatforms.Order().ToList(), selectedStores.Order().ToList(), Math.Max(0, SortBox.SelectedIndex))
            : old with { Name = name };
        if (old == null) filterPresets.Add(next);
        else filterPresets[index] = next;
        if (!SaveLibrary())
        {
            filterPresets.RemoveAt(index);
            if (old != null) filterPresets.Insert(index, old);
            FilterPresetStatus.Text = "The preset could not be saved.";
            return;
        }
        FilterPresetName.Text = "";
        ShowFilterPresets(next);
        FilterPresetStatus.Text = rename ? "Preset renamed." : "Preset saved.";
    }

    private void DeleteFilterPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (FilterPresetBox.SelectedItem is not FilterPreset old) { FilterPresetStatus.Text = "Choose a preset to delete."; return; }
        var index = filterPresets.IndexOf(old);
        filterPresets.RemoveAt(index);
        if (!SaveLibrary())
        {
            filterPresets.Insert(index, old);
            FilterPresetStatus.Text = "The preset could not be deleted.";
            return;
        }
        ShowFilterPresets();
        FilterPresetStatus.Text = "Preset deleted.";
    }
}
