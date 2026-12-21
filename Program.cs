using Avalonia;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using LootDrop.Services;

namespace LootDrop;

internal class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Uninstall does not need to open a user library.
        if (OperatingSystem.IsWindows() && UninstallCommand.Requested(args)) return UninstallCommand.Run(args);

        string dataRoot;
        try { dataRoot = AppPaths.DataRoot; }
        catch (IOException ex)
        {
            if (OperatingSystem.IsWindows()) _ = MessageBox(IntPtr.Zero, ex.Message, "LootDrop could not open its data", 0x10);
            else Console.Error.WriteLine(ex.Message);
            return 1;
        }
        ProblemReporter.Initialize();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ProblemReporter.Record("Unexpected error (LootDrop had to close)", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { ProblemReporter.Record("Unobserved background error", e.Exception); e.SetObserved(); };

        // After a portable self-update the new copy waits for the old one to exit before taking its place.
        if (PortableUpdater.AfterUpdateProcess(args) is { } oldProcess) PortableUpdater.WaitForExit(oldProcess);
        // One LootDrop per data folder. A visible launch shows the running copy; a tray launch leaves it alone.
        using var instance = SingleInstance.TryAcquire(dataRoot);
        if (instance == null)
        {
            if (SingleInstance.ShouldShowExisting(args)) SingleInstance.SignalExisting(dataRoot);
            return 0;
        }
        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);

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
