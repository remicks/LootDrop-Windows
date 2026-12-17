using Avalonia;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using LootDrop.Services;

namespace LootDrop;

internal class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Read-only packaged-build diagnostic. No UI, network, settings, or app initialization.
        if (args.Length == 1 && string.Equals(args[0], "--report-update-feed", StringComparison.Ordinal))
            return UpdateService.PackagedFeed switch
            {
                UpdateFeedMode.Legacy => 40,
                UpdateFeedMode.Bridge => 41,
                UpdateFeedMode.Organization => 42,
                _ => 43
            };
        ProblemReporter.Initialize();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ProblemReporter.Record("Unexpected error (LootDrop had to close)", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { ProblemReporter.Record("Unobserved background error", e.Exception); e.SetObserved(); };
        // Windows Installed apps (and DegenHub) run "LootDrop.exe --uninstall" for copies installed by LootDrop Setup.
        if (OperatingSystem.IsWindows() && UninstallCommand.Requested(args)) return UninstallCommand.Run(args);

        // After a portable self-update the new copy waits for the old one to exit before taking its place.
        if (PortableUpdater.AfterUpdateProcess(args) is { } oldProcess) PortableUpdater.WaitForExit(oldProcess);
        // One LootDrop per data folder. A visible launch shows the running copy; a tray launch leaves it alone.
        using var instance = SingleInstance.TryAcquire(AppPaths.DataRoot);
        if (instance == null)
        {
            if (SingleInstance.ShouldShowExisting(args)) SingleInstance.SignalExisting(AppPaths.DataRoot);
            return 0;
        }
        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static bool UseSoftwareRenderer()
    {
        try
        {
            return new Services.LocalLibraryService().Load().ForceSoftwareRendering;
        }
        catch { return false; }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
        if (OperatingSystem.IsWindows() && UseSoftwareRenderer())
            builder = builder.With(new Win32PlatformOptions { RenderingMode = new[] { Win32RenderingMode.Software } });
        return builder;
    }
}
