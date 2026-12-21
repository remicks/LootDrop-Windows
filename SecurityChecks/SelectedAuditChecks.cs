using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;

internal static class SelectedAuditChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        var host = Directory.CreateDirectory(Path.Combine(root, "host")).FullName;
        check(AppPaths.Resolve(host) == (AppPaths.LocalDataRoot, false), "Absent portable marker selects installed storage");
        File.WriteAllText(Path.Combine(host, AppPaths.PortableFolderName), "unchanged");
        try { AppPaths.Resolve(host); throw new Exception("Unusable portable marker fell back to host"); }
        catch (IOException) { check(true, "Unusable portable marker stops instead of selecting the host library"); }

        var library = new LocalLibraryService(Path.Combine(root, "prefs"));
        library.Save(new LibraryState());
        var w = new MainWindow(library, false);
        w.Show(); Dispatcher.UIThread.RunJobs();
        T Get<T>(string name) where T : Control => w.FindControl<T>(name)!;
        void Call(string method, object? sender = null) => typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(w, new object?[] { sender, new RoutedEventArgs() });

        var presets = Get<StackPanel>("FilterPresetPanel");
        var toggle = Get<Button>("FilterPresetsButton");
        check(!presets.IsVisible, "Filter preset options are collapsed by default to keep offers in view");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(presets.IsVisible, "The inline Presets button opens the filter preset controls");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(!presets.IsVisible, "The inline Presets button closes the filter preset controls");
        Call("Platform_Click", Get<Button>("PlatformPC"));
        Get<ComboBox>("SortBox").SelectedIndex = 2;
        check(library.Load().SelectedPlatforms.Count == 0, "Transient filter saves do not write on the click");
        Get<TextBox>("FilterPresetName").Text = "Expires on PC";
        Call("AddFilterPreset_Click");
        var saved = library.Load().FilterPresets.Single();
        check(saved is { Name: "Expires on PC", SortIndex: 2 } && saved.Platforms.SequenceEqual(new[] { "PC" }),
            "Saving a named preset captures typed filters and flushes the pending transient write");
        Call("ClearFilters_Click");
        Call("UseFilterPreset_Click");
        check(Get<ComboBox>("SortBox").SelectedIndex == 2, "Apply restores the named preset after reset");
        Get<TextBox>("FilterPresetName").Text = "Expiry";
        Call("RenameFilterPreset_Click");
        check(library.Load().FilterPresets.Single().Name == "Expiry", "Rename persists only the selected preset");
        Call("DeleteFilterPreset_Click");
        check(library.Load().FilterPresets.Count == 0, "Delete persists preset removal");

        var text = (string)typeof(MainWindow).GetMethod("BuildFeedHealthReport", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, null)!;
        check(FeedCacheService.Sources.All(x => text.Contains(x + ":")) &&
            text.Contains("live 0; cached 0") && !text.Contains(root), "Feed report has fixed providers and counts and no private paths");
        Call("Platform_Click", Get<Button>("PlatformAndroid"));
        w.AllowExit(); w.Close(); Dispatcher.UIThread.RunJobs();
        check(library.Load().SelectedPlatforms.Contains("Android"), "Close flushes the pending filter preferences");
    }
}
