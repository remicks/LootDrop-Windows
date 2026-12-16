using System;
using System.Linq;
using System.IO;
using Avalonia.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using LootDrop.Services;

namespace LootDrop.Views;

public partial class MainWindow
{
    private string _fontKey = "outfit";
    private string? fontDraft;
    private string _settingsCategory = "general";
    private bool _updatingFont, _updatingCategory;
    private static readonly string[] SettingsCategories = { "general", "startup", "appearance", "updates", "about", "library", "activity" };
    private static readonly string[] SettingsTitles = { "General", "Window & tray", "Appearance", "Updates", "Help & About", "Library & backups", "Activity & reports" };
    private void InitializeSettingsInterface()
    {
        _updatingFont = true;
        FontChoiceBox.ItemsSource = FontCatalog.Choices;
        FontChoiceBox.SelectedItem = FontCatalog.Resolve(_fontKey);
        _updatingFont = false;
        FontLicenseText.Text = string.Join("\n\n", FontCatalog.Choices.Where(c => c.LicenseStem != null).Select(choice => {
            using var stream = AssetLoader.Open(new Uri("avares://LootDrop/Assets/Fonts/" + choice.LicenseStem + "-OFL.txt"));
            using var reader = new StreamReader(stream); return choice.Name + "\n" + reader.ReadToEnd(); }));
        FontAvailabilityText.Text = "20 offline typefaces and six Windows font choices. Preview changes instantly, then Save or Discard.";
        ApplyAppFont();
        SelectSettingsCategory("general");
    }
    private void FontChoice_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || _updatingFont || FontChoiceBox.SelectedItem is not AppFontChoice choice) return;
        fontDraft = choice.Key == _fontKey ? null : choice.Key;
        RenderFont(choice);
        SaveFontPreviewButton.IsEnabled = DiscardFontPreviewButton.IsEnabled = fontDraft != null;
        FontPreviewStatus.Text = fontDraft == null ? "Saved font" : $"Previewing {choice.Name}. Save or discard.";
    }

    private void SaveFontPreview_Click(object? sender, RoutedEventArgs e)
    {
        if (fontDraft == null) return;
        var previous = _fontKey;
        _fontKey = fontDraft;
        if (SaveLibrary()) { ApplyAppFont(); FontPreviewStatus.Text = "Font saved."; }
        else { _fontKey = previous; FontPreviewStatus.Text = "Could not save the font. The preview is still available."; }
    }

    private void DiscardFontPreview_Click(object? sender, RoutedEventArgs e) => ApplyAppFont();

    private void ApplyAppFont()
    {
        var choice = FontCatalog.Resolve(_fontKey);
        _fontKey = choice.Key;
        fontDraft = null;
        var updating = _updatingFont;
        _updatingFont = true;
        try { FontChoiceBox.SelectedItem = choice; }
        finally { _updatingFont = updating; }
        SaveFontPreviewButton.IsEnabled = DiscardFontPreviewButton.IsEnabled = false;
        FontPreviewStatus.Text = "Saved font";
        RenderFont(choice);
    }

    private void RenderFont(AppFontChoice choice)
    {
        FontFamily = choice.Family;
        if (Application.Current != null) Application.Current.Resources["InterfaceFont"] = choice.Family;
        FontDescriptionText.Text = choice.Description + (choice.LicenseStem == null ? ". Nothing is installed in Windows." : ". Embedded in LootDrop; nothing is installed in Windows.");
        FontPreviewText.FontFamily = choice.Family;
    }
    private void SettingsCategory_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        { if (currentSection != "settings") NavigateTo("settings"); SelectSettingsCategory(key); SettingsCategoryTitle.Focus(); }
    }
    private void SettingsCategory_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updatingCategory && SettingsCategoryBox.SelectedIndex >= 0)
            SelectSettingsCategory(SettingsCategories[SettingsCategoryBox.SelectedIndex]);
    }
    private void SelectSettingsCategory(string key)
    {
        var index = Array.IndexOf(SettingsCategories, key);
        if (index < 0) index = 0;
        _settingsCategory = SettingsCategories[index];
        var panels = new Control[] { SettingsGeneralPanel, SettingsStartupPanel, SettingsDockPanel, SettingsNavigationPanel,
            SettingsFontPanel, SettingsAppearancePanel, SettingsLibraryPanel, UpdatesPanel, SettingsActivityPanel, SettingsAboutPanel };
        var categories = new[] { "general", "startup", "startup", "startup", "appearance", "appearance", "library", "updates", "activity", "about" };
        if (SettingsCategories[index] == "activity") RefreshActivityPanel();
        for (var i = 0; i < panels.Length; i++) panels[i].IsVisible = categories[i] == _settingsCategory;
        SettingsCategoryTitle.Text = SettingsTitles[index];
        SettingsCategoryDescription.Text = _settingsCategory switch
        {
            "general" => "Keep discovery simple and choose which filters to remember.",
            "startup" => "Choose startup, tray behavior, navigation and window layout.",
            "appearance" => "Choose a font, palette and icon, then adjust the background and display.",
            "updates" => "Check, download or install releases when you choose. Nothing installs without your confirmation.",
            "library" => "Keep your collection backed up and move it between computers.",
            "activity" => "See recent refreshes and any problem reports saved on this PC.",
            _ => "Search Help, review diagnostics and learn about this copy of LootDrop."
        };
        _updatingCategory = true;
        SettingsCategoryBox.SelectedIndex = index;
        _updatingCategory = false;
        foreach (var button in SettingsSubmenu.Children.OfType<Button>())
            button.Classes.Set("selected", button.Tag as string == _settingsCategory);
        SettingsScroll.Offset = default;
        SectionHeaderText.Text = "Settings / " + SettingsTitles[index];
        if (SettingsSubmenu.IsVisible) Dispatcher.UIThread.Post(() => { if (SettingsSubmenu.IsVisible) SettingsSubmenu.BringIntoView(new Rect(0, -44, SettingsSubmenu.Bounds.Width, SettingsSubmenu.Bounds.Height + 44)); }, DispatcherPriority.Loaded);
    }
    private void UpdateSettingsNavigation()
    {
        SettingsSubmenu.IsVisible = currentSection == "settings" && !sidebarCollapsed && !_dockAppearance;
        SectionHeaderText.IsVisible = currentSection is "settings" or "themes" or "signin" or "help";
        SearchBox.IsVisible = !SectionHeaderText.IsVisible;
        HeaderActions.IsVisible = !SectionHeaderText.IsVisible;
        if (currentSection == "settings") SelectSettingsCategory(_settingsCategory);
        else SectionHeaderText.Text = currentSection switch { "themes" => "Appearance / Themes & icons", "signin" => "Store sign-in shortcuts", "help" => "Help & feature guide", _ => "Discover" };
        SettingsCategoryBox.IsVisible = _dockAppearance || sidebarCollapsed;
    }
}
