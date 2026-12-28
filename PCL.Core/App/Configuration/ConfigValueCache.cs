using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace PCL.Core.App.Configuration;

public struct ConfigValueCache<TValue>()
{
    private TValue? _cachedValue;
    private bool _hasCachedValue = false;

    private ConcurrentDictionary<object, TValue>? _cacheWithContext;

    /// <summary>
    /// 检查指定上下文参数的缓存是否存在。
    /// </summary>
    /// <param name="argument">上下文参数</param>
    public bool Exists(object? argument = null)
    {
        return argument is null
            ? _hasCachedValue
            : Volatile.Read(ref _cacheWithContext)?.ContainsKey(argument) == true;
    }

    /// <summary>
    /// 尝试读取缓存值。
    /// </summary>
    /// <param name="value">若已缓存则为输出值，否则为默认值</param>
    /// <param name="argument">上下文参数</param>
    /// <returns>若已缓存则为 <c>true</c>，否则为 <c>false</c></returns>
    public bool TryRead(
        [NotNullWhen(true)] out TValue? value,
        object? argument = null)
    {
        if (argument is null && _hasCachedValue)
        {
            value = _cachedValue!;
            return true;
        }

        if (argument is not null
            && Volatile.Read(ref _cacheWithContext) is { } cache
            && cache.TryGetValue(argument, out var cached))
        {
            value = cached!;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 写入缓存值。
    /// </summary>
    /// <param name="value">输入值</param>
    /// <param name="argument">上下文参数</param>
    public void Write(TValue value, object? argument = null)
    {
        if (argument is not null)
        {
            LazyInitializer.EnsureInitialized(ref _cacheWithContext)[argument] = value;
            return;
        }

        _cachedValue = value;
        _hasCachedValue = true;
    }

    /// <summary>
    /// 清除缓存值。<br/>
    /// 若缓存存在则清除并返回 <c>true</c>，否则返回 <c>false</c>。
    /// </summary>
    /// <param name="argument">上下文参数</param>
    public bool Invalidate(object? argument)
    {
        if (argument is not null)
            return Volatile.Read(ref _cacheWithContext)?.TryRemove(argument, out _) == true;
        if (!_hasCachedValue) return false;
        _cachedValue = default;
        _hasCachedValue = false;
        return true;
    }

    public void InvalidateAll()
    {
        Volatile.Read(ref _cacheWithContext)?.Clear();
        _cachedValue = default;
        _hasCachedValue = false;
    }
}
