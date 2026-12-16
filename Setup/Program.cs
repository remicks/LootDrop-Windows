using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using LootDrop.Services;

namespace LootDrop.Setup;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return 1603; // Installation.ExitFailed
        if (QuietUpdateOnly.Requested(args))
            return QuietUpdateOnly.Run(args, ReleaseVersion.Normalize(typeof(Program).Assembly.GetName().Version!),
                () => typeof(Program).Assembly.GetManifestResourceStream("LootDrop-app.zip"));
        var options = SetupOptions.Parse(args);
#if SETUP_TESTS
        // Test build only: the UI test empties its folder first, so it refuses a folder that holds anything it didn't make.
        if (options.UiTestFolder is { } testFolder && !SetupWindow.IsUiTestFolder(testFolder)) return Installation.ExitFailed;
#else
        // The shipped setup has no test switches: --ui-test (empties a folder) and --payload (installs a ZIP that isn't signed)
        // exist only in the test build Build-Tester-Releases.ps1 makes with -p:SetupTests=true.
        options = options with { UiTestFolder = null, Payload = null };
#endif
        SetupApp.Options = options;
        return AppBuilder.Configure<SetupApp>().UsePlatformDetect().LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}

/// <summary>LootDrop's default look (Purple, Outfit) with the app's own shared styles; the user's own theme lives in the app.</summary>
internal sealed class SetupApp : Application
{
    public static SetupOptions Options { get; set; } = SetupOptions.Parse(Array.Empty<string>());
    public const string ResourceRoot = "avares://LootDrop-Setup/";
    public static FontFamily InterfaceFont { get; } = new(ResourceRoot + "Assets/Fonts#Outfit");

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        foreach (var file in new[] { "Styles/Controls.axaml", "Styles/Interface.axaml" })
            Styles.Add(new StyleInclude(new Uri(ResourceRoot)) { Source = new Uri(ResourceRoot + file) });
        var palette = ThemeCatalog.Resolve("Purple");
        foreach (var brush in ThemeCatalog.Brushes(palette)) Resources[brush.Key] = new SolidColorBrush(Color.Parse(brush.Value));
        Resources["InterfaceFont"] = InterfaceFont;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && OperatingSystem.IsWindows()) ShowSetup(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ShowSetup(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var window = new SetupWindow(Options);
        // An error nothing else caught (in a click handler, say) ends on the Done page with the reason instead of closing setup mid-install.
        Dispatcher.UIThread.UnhandledException += (_, e) => { e.Handled = true; window.ShowUnexpectedError(e.Exception); };
        window.Closed += (_, _) => desktop.Shutdown(window.ExitCode);
        desktop.MainWindow = window;
        window.Show();
    }
}
