using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;

internal static class SharedUiChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        check(FamilyPalette.Read(Bytes("""{"version":1,"accent":"#12abEF","format":"family-palette"}""")) == "#12ABEF", "Palette interchange reads fields in any order and normalizes ASCII hex");
        check(Encoding.UTF8.GetString(FamilyPalette.Write("#12abEF")) == """{"format":"family-palette","version":1,"accent":"#12ABEF"}""", "Palette export contains exactly its format, version and committed accent");
        foreach (var bad in new[] {
            """{"format":"family-palette","version":1,"accent":"#123456","font":"ignore"}""",
            """{"format":"family-palette","version":1,"accent":"#123456","accent":"#ABCDEF"}""",
            """{"format":"family-palette","version":2,"accent":"#123456"}""",
            """{"format":"family-theme","version":1,"accent":"#123456"}""",
            """{"format":"family-palette","version":"1","accent":"#123456"}""",
            """{"format":"family-palette","version":1,"accent":"#123456FF"}""",
            """{"format":"family-palette","version":1,"accent":"#ＦＦ0000"}""",
            """{"format":"family-palette","version":1,"accent":"#12345G"}""",
            """{"format":"family-palette","version":1,"accent":["#123456"]}""",
            """{"format":"family-palette","accent":"#123456"}""",
            """{"format":"family-palette","version":1,"accent":"#123456",}""",
            """[]""", new string(' ', FamilyPalette.MaximumBytes + 1) })
        {
            try { _ = FamilyPalette.Read(Bytes(bad)); check(false, "Invalid palette accepted"); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { check(true, "Malformed, oversized or non-schema palette rejected"); }
        }

        var library = new LocalLibraryService(Path.Combine(root, "shared-ui-single"));
        library.Save(new LibraryState
        {
            ThemeName = "Gold", IncludePrereleases = false,
            LastUpdateCheckUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            CustomThemes = new() { new CustomThemeRecord { Name = "Keep me", Hex = "#123456", BasePreset = "Purple" } }
        });
        var window = new MainWindow(library, false); window.Show(); Settle();
        void Settle() => Dispatcher.UIThread.RunJobs();
        void Click(string name) { window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle(); }
        Color Accent() => ((SolidColorBrush)window.Resources["AccentBrush"]!).Color;
        void Preview(string color)
        {
            typeof(MainWindow).GetMethod("PreviewAccent", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, new[] { color });
            Settle();
        }
        Click("NavSettings");
        var categories = window.FindControl<StackPanel>("SettingsSubmenu")!.Children.OfType<Button>().Select(b => b.Content as string).ToArray();
        check(categories.Take(5).SequenceEqual(new[] { "General", "Window & tray", "Appearance", "Updates", "Help & About" }), "Common Settings order is exact");
        check(window.FindControl<TextBlock>("InstalledVersionText")!.Text!.Contains("Current version:") &&
            window.FindControl<TextBlock>("InstalledVersionText")!.Text!.Contains("Unpacked") &&
            window.FindControl<TextBlock>("ChannelStatusText")!.Text!.Contains("Stable releases only") &&
            !window.FindControl<TextBlock>("LastCheckedText")!.Text!.EndsWith("not yet"), "Current copy, channel and saved check time are distinct");
        check(MainWindow.CopyKind(true, false) == "Installed" && MainWindow.CopyKind(false, true) == "Portable", "Installed and portable copy labels remain distinct");
        check(MainWindow.RedactedDiagnostics(new Version(0, 8, 6), false, true, false) ==
            "LootDrop Windows 0.8.6\nCopy type: Portable\nUpdate channel: Stable releases only",
            "Diagnostics allowlist contains only version, copy type and channel");
        window.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null); Settle();
        var help = window.FindControl<TextBox>("HelpSearchBox")!;
        check(help.IsVisible && help.IsFocused, "F1 opens and focuses searchable offline Help");

        Click("NavThemes");
        var before = Accent();
        var slider = window.FindControl<Slider>("RedSlider")!;
        slider.Value = slider.Value == 50 ? 120 : 50; Settle();
        check(Accent() != before && window.FindControl<Button>("ApplyAccentPreviewButton")!.IsEnabled, "RGB slider previews resources without applying a saved theme");
        window.FindControl<CheckBox>("StartInTrayCheck")!.IsChecked = true; Settle();
        check(library.Load().ThemeName == "Gold" && library.Load().StartInTray, "Unrelated startup save cannot persist the accent draft");
        Click("DiscardAccentPreviewButton");
        check(Accent() == before && !window.FindControl<Button>("ApplyAccentPreviewButton")!.IsEnabled, "Discard restores the committed palette");
        Preview(FamilyPalette.Read(FamilyPalette.Write("#315B97")));
        check(library.Load().ThemeName == "Gold", "Imported palette preview has not changed saved appearance");
        Click("ApplyAccentPreviewButton");
        check(library.Load().ThemeName == "Custom" && library.Load().CustomAccentHex == "#315B97" &&
            library.Load().CustomThemeBasePreset == "Gold", "Saving the preview persists only the accent on the existing palette base");
        Preview("#996633");
        window.AllowExit(); window.Close(); Settle();
        check(library.Load().CustomAccentHex == "#315B97", "Exit cannot persist a preview");
        window = new MainWindow(library, false, launchArguments: Array.Empty<string>());
        window.Show(); Settle();
        typeof(MainWindow).GetMethod("RestoreAppearanceDefaults", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
        check(library.Load().ThemeName == "Purple" && library.Load().CustomThemes.Single().Name == "Keep me" &&
            library.Load().StartInTray && !library.Load().IncludePrereleases, "Restore appearance defaults preserves saved themes, startup and update preferences");
        check(AutomationProperties.GetName(window.FindControl<TextBox>("CustomHexBox")!) == "Accent HEX code" &&
            AutomationProperties.GetName(window.FindControl<Slider>("RedSlider")!) == "Preview red channel", "Custom color controls expose screen reader names");
        window.AllowExit(); window.Close(); Settle();
    }
}
