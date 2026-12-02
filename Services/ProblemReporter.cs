using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LootDrop.Services;

/// <summary>
/// Saves a short local report when LootDrop hits an unexpected error or stops responding, and keeps going
/// where it safely can (ported from RMPCS 0.14.8). Nothing is uploaded; reports stay in the data folder.
/// </summary>
public static class ProblemReporter
{
    public const int MaxReports = 20;
    public const string Prefix = "LootDrop-problem-";
    private static readonly object Gate = new();
    private static string? _directory;
    private static Thread? _watchdog;

    public static string Directory => _directory ?? Path.Combine(AppPaths.DataRoot, "Reports");

    private static int _sequence;
    public static void Initialize(string? directory = null) => _directory = directory ?? Path.Combine(AppPaths.DataRoot, "Reports");

    /// <summary>Writes one report and prunes old ones. Never throws; a reporting failure must not cause another.</summary>
    public static string? Record(string kind, Exception? error = null, string? details = null)
    {
        try
        {
            lock (Gate)
            {
                var folder = Directory;
                System.IO.Directory.CreateDirectory(folder);
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
                // The sequence keeps reports written in the same millisecond in order, so the newest sorts first.
                var path = Path.Combine(folder, $"{Prefix}{stamp}-{++_sequence:D6}-{Guid.NewGuid().ToString("N")[..6]}.txt");
                var text = new StringBuilder()
                    .AppendLine("LootDrop problem report")
                    .AppendLine("Kind: " + Sanitize(kind))
                    .AppendLine("Time (UTC): " + DateTime.UtcNow.ToString("u"))
                    .AppendLine("Version: " + UpdateService.CurrentVersionText)
                    .AppendLine("Windows: " + Environment.OSVersion.VersionString + " · " + RuntimeInformation.ProcessArchitecture)
                    .AppendLine("Portable data: " + (AppPaths.IsPortable ? "yes" : "no"));
                if (details != null) text.AppendLine().AppendLine(Sanitize(details));
                if (error != null) text.AppendLine().AppendLine(error.ToString());
                text.AppendLine().AppendLine("This report stays on this PC. It does not include your collection, themes or store details.");
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                foreach (var old in List().Skip(MaxReports)) TryDelete(old.FullName);
                return path;
            }
        }
        catch (Exception ex) { Debug.WriteLine($"Problem report could not be saved: {ex.Message}"); return null; }
    }

    public static IReadOnlyList<FileInfo> List()
    {
        try
        {
            var folder = new DirectoryInfo(Directory);
            if (!folder.Exists) return Array.Empty<FileInfo>();
            return folder.GetFiles(Prefix + "*.txt").Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToArray();
        }
        catch (Exception) { return Array.Empty<FileInfo>(); }
    }

    public static int DeleteAll() => List().Count(f => TryDelete(f.FullName));

    private static bool TryDelete(string path) { try { File.Delete(path); return true; } catch (Exception) { return false; } }

    private static string Sanitize(string value) => new(value.Take(4000).Select(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t' ? ' ' : c).ToArray());

    /// <summary>
    /// Records once per freeze when the UI thread does not answer for longer than the threshold.
    /// A gap in the watchdog's own loop (sleep/hibernate) is not treated as a freeze.
    /// </summary>
    public static void StartWatchdog(Action<Action> postToUi, TimeSpan threshold)
    {
        if (_watchdog != null) return;
        long lastPong = Environment.TickCount64;
        _watchdog = new Thread(() =>
        {
            var lastLoop = Environment.TickCount64;
            var reported = false;
            while (true)
            {
                Thread.Sleep(1000);
                var now = Environment.TickCount64;
                var suspended = now - lastLoop > 5000;
                lastLoop = now;
                if (suspended) { Interlocked.Exchange(ref lastPong, now); reported = false; continue; }
                try { postToUi(() => Interlocked.Exchange(ref lastPong, Environment.TickCount64)); } catch (Exception) { return; }
                var silent = now - Interlocked.Read(ref lastPong);
                if (silent > threshold.TotalMilliseconds && !reported)
                {
                    reported = true;
                    Record("Window stopped responding", details: $"The window did not respond for more than {threshold.TotalSeconds:0} seconds. LootDrop kept running.");
                }
                else if (silent <= 1500) reported = false;
            }
        }) { IsBackground = true, Name = "LootDrop responsiveness watchdog", Priority = ThreadPriority.BelowNormal };
        _watchdog.Start();
    }
}
