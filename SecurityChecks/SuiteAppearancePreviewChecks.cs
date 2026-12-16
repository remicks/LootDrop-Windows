using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LootDrop.Services;
using LootDrop.Views;

internal static class SuiteAppearancePreviewChecks
{
    internal static void Capture(Action<bool,string> check, string folder)
    {
        Directory.CreateDirectory(folder);
        var library = new LocalLibraryService(Path.Combine(folder, "fixture-state"));
        library.Save(new LibraryState { ThemeName = "Gold", AppFontKey = "outfit" });
        AppBuilder.Configure<LootDrop.App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var w = new MainWindow(library, false) { Width = 1240, Height = 840 };
        w.Show();
        void Settle() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle(); }
        void Named(string n) => Click(w.FindControl<Button>(n)!);
        void Save(string file)
        {
            Settle();
            using var shot = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("No headless frame");
            shot.Save(Path.Combine(folder, file), new PngBitmapEncoderOptions());
        }

        Named("NavSettings");
        Click(w.GetLogicalDescendants().OfType<Button>().Single(b => b.Tag as string == "appearance"));
        w.FindControl<ComboBox>("FontChoiceBox")!.SelectedItem = FontCatalog.Resolve("inter"); Settle();
        check(library.Load().AppFontKey == "outfit" && w.FontFamily.Name == "Inter", "Inter live preview is not persisted");
        Named("NavThemes");
        Click(w.GetLogicalDescendants().OfType<Button>().Single(b => b.Tag as string == "Grandaddy Purple"));
        w.FindControl<ComboBox>("ThemeModeBox")!.SelectedIndex = 1; Settle();
        check(w.FindControl<Image>("ThemeBackgroundImage")!.Source != null && library.Load().ThemeName == "Gold" && library.Load().ThemeMode == "Preferred",
            "Bundled wallpaper and Dark mode render without mutating legacy Gold or saved mode");
        Save("LootDrop-Grandaddy-Purple-Dark-Inter.png");
        Click(w.GetLogicalDescendants().OfType<Button>().Single(b => b.Tag as string == "Arctic Day"));
        w.FindControl<ComboBox>("ThemeModeBox")!.SelectedIndex = 2; Settle();
        Save("LootDrop-Arctic-Day-Light-Inter.png");
        Named("DiscardAccentPreviewButton");
        check(library.Load().ThemeName == "Gold" && ThemeCatalog.Resolve("Gold").Hex == "#DAA53B" &&
            ThemeCatalog.Resolve("suite-gold").Hex == "#EAC75F", "Discard restores original Gold without conflating canonical Gold");
        w.AllowExit(); w.Close(); Settle();
        check(library.Load().AppFontKey == "outfit", "Exit cannot save a font preview");
    }
}
