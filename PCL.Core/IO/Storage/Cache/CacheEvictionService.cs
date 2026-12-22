using System;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.IO.Storage.Cache.Model;
using PCL.Core.Logging;

namespace PCL.Core.IO.Storage.Cache;

internal class CacheEvictionService(SqliteCacheStorage db, FileCacheStorage files, CacheOptions options)
{
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private readonly object _startLock = new();

    public void Start()
    {
        lock (_startLock)
        {
            if (_loop is not null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => _EvictionLoopAsync(token), token);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_startLock)
        {
            cts = _cts;
            loop = _loop;
            _cts = null;
            _loop = null;
        }

        if (cts == null || loop == null)
            return;
        using (cts)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await loop.ConfigureAwait(false);
        }
    }

    public void CheckThreshold()
    {
        // NOTE: this method will not be implemented
        // because current eviction strategy is enough to keep the cache size under control without checking threshold after each write operation.
    }

    private async Task _EvictionLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task
                    .Delay(options.EvictionInterval, options.TimeProvider, ct)
                    .ConfigureAwait(false);
                await db
                    .DeleteExpiredAsync(options.TimeProvider.GetUtcNow().UtcDateTime, ct)
                    .ConfigureAwait(false);

                var stats = await db.GetStatsAsync(ct).ConfigureAwait(false);
                var excess = stats.TotalSizeBytes - (options.MaxCacheSize - options.ReserveBytes);
                if (excess > 0)
                {
                    await _EvictAsync(excess, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "CacheEviction", $"An error occurred while evicting cache entries:");
            }
        }
    }

    private async Task _EvictAsync(long targetBytes, CancellationToken ct)
    {
        var freed = 0L;
        const int batchSize = 50;

        while (freed < targetBytes && !ct.IsCancellationRequested)
        {
            var candidates = await db.GetEvictionCandidatesAsync(batchSize, ct).ConfigureAwait(false);
            if (candidates.Count == 0)
            {
                return;
            }

            foreach (var can in candidates)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                await db.DeleteAsync(can.CacheKey!, ct).ConfigureAwait(false);

                if (can.EntryType is EntryType.FileRef && can.FileHash is not null)
                {
                    await files.ForceDeleteAsync(can.FileHash).ConfigureAwait(false);
                }

                freed += can.DataSize;
            }
        }
    }
}

public record CacheEntryEvictedEventArgs(string Key, long DataSize, int Priority, long HitCount);