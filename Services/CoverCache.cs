using System;
using System.Collections.Generic;

namespace LootDrop.Services;

/// <summary>
/// Cover images by URL, so a refresh doesn't download every cover again. Keeps the downloaded bytes (each refresh decodes its own
/// bitmaps, off the UI thread) in memory within a byte budget; the least recently used covers go first. Thread-safe.
/// </summary>
public sealed class CoverCache(long maxBytes = 48L * 1024 * 1024)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<(string Url, byte[] Bytes)>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Url, byte[] Bytes)> _order = new();
    private long _bytes;

    public int Count { get { lock (_gate) return _entries.Count; } }
    public long Bytes { get { lock (_gate) return _bytes; } }

    public bool TryGet(string url, out byte[] bytes)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(url, out var node))
            {
                _order.Remove(node); _order.AddFirst(node);
                bytes = node.Value.Bytes;
                return true;
            }
        }
        bytes = Array.Empty<byte>();
        return false;
    }

    /// <summary>Adds or refreshes a cover; call it only with bytes that decoded.</summary>
    public void Add(string url, byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > maxBytes) return;
        lock (_gate)
        {
            if (_entries.Remove(url, out var old)) { _order.Remove(old); _bytes -= old.Value.Bytes.Length; }
            _entries[url] = _order.AddFirst((url, bytes));
            _bytes += bytes.Length;
            while (_bytes > maxBytes && _order.Last is { } last)
            {
                _order.RemoveLast(); _entries.Remove(last.Value.Url); _bytes -= last.Value.Bytes.Length;
            }
        }
    }
}
