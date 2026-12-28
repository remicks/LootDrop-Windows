using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LootDrop.Services;

/// <summary>
/// Keeps one LootDrop per data folder in this Windows session. A visible second launch shows the existing app;
/// a tray-only launch leaves it alone. Two copies never write the same collection file.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly InstanceLease _lease;
    private readonly EventWaitHandle _showRequest;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(InstanceLease lease, EventWaitHandle showRequest) { _lease = lease; _showRequest = showRequest; }

    public static bool WantsTray(IEnumerable<string> args) =>
        args.Any(arg => arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));
    public static bool ShouldShowExisting(IEnumerable<string> args) => !WantsTray(args);

    /// <summary>Session-local object names derived from the data folder, never containing the path itself.</summary>
    public static string BaseName(string dataRoot)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataRoot.ToUpperInvariant())))[..16];
        return @"Local\LootDrop-v2-" + hash;
    }

    /// <summary>Returns the owner handle, or null when another copy already owns this data folder.</summary>
    public static SingleInstance? TryAcquire(string dataRoot)
    {
        var lease = InstanceLease.TryAcquire(dataRoot);
        if (lease == null) return null;
        try { return new SingleInstance(lease, new EventWaitHandle(false, EventResetMode.AutoReset, BaseName(dataRoot) + "-show")); }
        catch { lease.Dispose(); throw; }
    }

    /// <summary>Asks the running copy to show its window. Returns false if it could not be reached.</summary>
    public static bool SignalExisting(string dataRoot)
    {
        try
        {
            using var handle = EventWaitHandle.OpenExisting(BaseName(dataRoot) + "-show");
            return handle.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException) { return false; }
    }

    public void ListenForShowRequests(Action onShow)
    {
        _registration?.Unregister(null);
        _registration = ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => onShow(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showRequest.Dispose();
        _lease.Dispose();
    }
}

// The same instance lock, without any show-request event or ThreadPool dependency.
// Uninstall holds this lease until its file and registry operations finish, even
// after removing the self-contained runtime containing System.Threading.ThreadPool.
public sealed class InstanceLease : IDisposable
{
    private readonly Mutex _mutex;
    private InstanceLease(Mutex mutex) => _mutex = mutex;

    public static InstanceLease? TryAcquire(string dataRoot)
    {
        var mutex = new Mutex(true, SingleInstance.BaseName(dataRoot), out var created);
        if (!created)
        {
            try { if (!mutex.WaitOne(0)) { mutex.Dispose(); return null; } }
            catch (AbandonedMutexException) { }
            catch { mutex.Dispose(); throw; }
        }
        return new InstanceLease(mutex);
    }

    public void Dispose()
    {
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex.Dispose();
    }
}
