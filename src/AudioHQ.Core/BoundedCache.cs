using System;
using System.Collections.Generic;

namespace AudioHQ.Core;

/// <summary>
/// Small thread-safe cache with a fixed capacity (least-recently-used eviction) and an
/// optional per-entry time-to-live. The app-mixer snapshot path refreshes every 2 s, so
/// process metadata and icons would otherwise be re-resolved constantly; a plain static
/// dictionary would instead grow with every process/app ever seen. This keeps both sides
/// in check: bounded memory, and stale entries (a recycled pid) expire.
/// </summary>
public sealed class BoundedCache<TKey, TValue>
    where TKey : notnull
{
    private readonly int _capacity;
    private readonly long _ttlMs;
    private readonly Func<long> _nowMs;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _lru = new();
    private readonly object _gate = new();

    private sealed class Entry
    {
        public TKey Key = default!;
        public TValue Value = default!;
        public long StoredAt;
    }

    /// <param name="capacity">Maximum number of entries kept; the least recently used entry
    /// is dropped when a new one would exceed it.</param>
    /// <param name="ttl">Entry lifetime; null or non-positive means entries never expire.</param>
    /// <param name="comparer">Key comparer (e.g. case-insensitive for file paths).</param>
    /// <param name="nowMs">Clock in milliseconds; tests inject a fake, production uses
    /// <see cref="Environment.TickCount64"/>.</param>
    public BoundedCache(
        int capacity,
        TimeSpan? ttl = null,
        IEqualityComparer<TKey>? comparer = null,
        Func<long>? nowMs = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _ttlMs = ttl is { } t && t > TimeSpan.Zero ? (long)t.TotalMilliseconds : 0;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(comparer);
    }

    /// <summary>Maximum number of entries this cache keeps.</summary>
    public int Capacity => _capacity;

    /// <summary>Entries currently held (after dropping any expired entry touched by a lookup).</summary>
    public int Count
    {
        get { lock (_gate) { return _map.Count; } }
    }

    /// <summary>
    /// Looks the key up. On a hit the entry becomes the most recently used and
    /// <paramref name="value"/> receives the stored value (which may be null for a nullable
    /// <typeparamref name="TValue"/>); an expired entry is dropped and treated as a miss.
    /// </summary>
    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                if (_ttlMs > 0 && _nowMs() - node.Value.StoredAt >= _ttlMs)
                {
                    _lru.Remove(node);
                    _map.Remove(key);
                }
                else
                {
                    _lru.Remove(node);
                    _lru.AddLast(node);
                    value = node.Value.Value;
                    return true;
                }
            }

            value = default!;
            return false;
        }
    }

    /// <summary>
    /// Adds or replaces an entry, refreshing its timestamp and recency. When the cache is
    /// full the least recently used entry is evicted; a repeated key never adds a second
    /// entry.
    /// </summary>
    public void Set(TKey key, TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                existing.Value.Value = value;
                existing.Value.StoredAt = _nowMs();
                _lru.Remove(existing);
                _lru.AddLast(existing);
                return;
            }

            var node = new LinkedListNode<Entry>(
                new Entry { Key = key, Value = value, StoredAt = _nowMs() });
            _lru.AddLast(node);
            _map[key] = node;

            while (_map.Count > _capacity)
            {
                var oldest = _lru.First!;
                _lru.RemoveFirst();
                _map.Remove(oldest.Value.Key);
            }
        }
    }

    /// <summary>Drops every entry (used by tests; production caches age out on their own).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
        }
    }
}
