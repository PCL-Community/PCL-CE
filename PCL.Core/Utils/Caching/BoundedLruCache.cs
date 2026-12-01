using System;
using System.Collections.Generic;
using System.Threading;

namespace PCL.Core.Utils.Caching;

public sealed class BoundedLruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value, DateTime ExpiresAt)>> _nodes;
    private readonly Action<TValue>? _onEvicted;
    private readonly LinkedList<(TKey Key, TValue Value, DateTime ExpiresAt)> _order = new();
    private readonly Lock _sync = new();
    private readonly TimeSpan? _timeToLive;

    public BoundedLruCache(
        int capacity,
        TimeSpan? timeToLive = null,
        Action<TValue>? onEvicted = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (timeToLive is { } ttl && ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeToLive), timeToLive, null);

        _capacity = capacity;
        _nodes = new(capacity);
        _timeToLive = timeToLive;
        _onEvicted = onEvicted;
    }

    public int Count
    {
        get
        {
            lock (_sync)
                return _nodes.Count;
        }
    }

    public TValue this[TKey key]
    {
        get => TryGetValue(key, out var value)
            ? value
            : throw new KeyNotFoundException($"缓存中不存在键：{key}");
        set
        {
            List<TValue>? evicted = null;
            lock (_sync)
            {
                var expiry = _timeToLive is { } ttl ? DateTime.UtcNow + ttl : DateTime.MaxValue;
                if (_nodes.TryGetValue(key, out var node))
                {
                    node.Value = (key, value, expiry);
                    _order.Remove(node);
                    _order.AddFirst(node);
                    return;
                }

                _nodes[key] = _order.AddFirst((key, value, expiry));
                while (_nodes.Count > _capacity && _order.Last is { } last)
                {
                    if (_onEvicted is not null)
                        (evicted ??= []).Add(last.Value.Value);
                    _order.RemoveLast();
                    _nodes.Remove(last.Value.Key);
                }
            }

            NotifyEvicted(evicted);
        }
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        TValue? expired = default;
        lock (_sync)
        {
            if (!_nodes.TryGetValue(key, out var node))
            {
                value = default!;
                return false;
            }

            if (node.Value.ExpiresAt > DateTime.UtcNow)
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }

            expired = node.Value.Value;
            _order.Remove(node);
            _nodes.Remove(key);
            value = default!;
        }

        _onEvicted?.Invoke(expired!);
        return false;
    }

    public bool ContainsKey(TKey key)
    {
        return TryGetValue(key, out _);
    }

    public void Clear()
    {
        List<TValue>? evicted = null;
        lock (_sync)
        {
            if (_onEvicted is not null)
                foreach (var node in _order)
                    (evicted ??= []).Add(node.Value);
            _nodes.Clear();
            _order.Clear();
        }

        NotifyEvicted(evicted);
    }

    private void NotifyEvicted(List<TValue>? evicted)
    {
        if (evicted is null || _onEvicted is null)
            return;
        foreach (var value in evicted)
            _onEvicted(value);
    }
}
