using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>联机大厅归一化健康状态。</summary>
public enum LobbyHealthState
{
    Unknown = 0,
    Operational = 1,
    Degraded = 2,
    Unavailable = 3,
    Maintenance = 4
}

/// <summary>联机大厅健康状态摘要。</summary>
public sealed record LobbyHealthSnapshot(
    LobbyHealthState State,
    string? DegradedReason,
    DateTimeOffset? ObservedAt,
    DateTimeOffset? ValidUntil,
    IReadOnlyList<ApiV3LobbyServiceStatus> AffectedServices)
{
    public bool RefreshFailed { get; init; }

    public bool BlocksLobbyUsage =>
        State is LobbyHealthState.Unavailable or LobbyHealthState.Maintenance;
}

/// <summary>基于 APIv3 <c>/v3/{org}/{project}/lobby/status</c> 的联机大厅健康监测服务。</summary>
public sealed class LobbyStatusService(ApiV3Client? client = null)
{
    private readonly ApiV3Client _client = client ?? new ApiV3Client();

    private readonly Lock _sync = new();
    private LobbyHealthSnapshot? _lastKnown;
    private Task<LobbyHealthSnapshot?>? _refresh;
    private DateTimeOffset _refreshAfter;

    public TimeSpan NextRefreshDelay
    {
        get
        {
            lock (_sync)
            {
                return TimeSpan.FromMilliseconds(
                    Math.Clamp(
                        (_refreshAfter - DateTimeOffset.UtcNow).TotalMilliseconds,
                        100,
                        60_000));
            }
        }
    }

    public Task<LobbyHealthSnapshot?> RefreshAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_refresh is null
                || (_refresh.IsCompleted && (force || _refreshAfter <= DateTimeOffset.UtcNow)))
                _refresh = _FetchAsync();
            return _refresh.WaitAsync(cancellationToken);
        }
    }

    private async Task<LobbyHealthSnapshot?> _FetchAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        LobbyHealthSnapshot? result;
        try
        {
            result = await TryGetStatusAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = null;
        }

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            if (result is { State: not LobbyHealthState.Unknown, ValidUntil: { } until }
                && until > now)
            {
                _lastKnown = result;
                _refreshAfter = until;
            }
            else
            {
                _refreshAfter = now.AddSeconds(5);
                if (_lastKnown?.ValidUntil is { } previous && previous > now)
                {
                    if (previous < _refreshAfter)
                        _refreshAfter = previous;
                    result = _lastKnown with
                    {
                        RefreshFailed = true
                    };
                }
                else if (result is null)
                {
                    result = new LobbyHealthSnapshot(LobbyHealthState.Unknown, null, null, null, [])
                    {
                        RefreshFailed = true
                    };
                }
            }
        }

        return result;
    }

    public async Task<LobbyHealthSnapshot?> TryGetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var raw = await _client.GetLobbyStatusAsync(cancellationToken).ConfigureAwait(false);
            return Normalize(raw);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Debug("Link", $"获取 APIv3 联机大厅健康状态失败，忽略并保持现有状态：{ex.Message}");
            return null;
        }
    }

    public static LobbyHealthSnapshot Normalize(ApiV3LobbyStatusResponse response)
    {
        if (response.ValidUntil <= DateTimeOffset.UtcNow)
            return new LobbyHealthSnapshot(
                LobbyHealthState.Unknown,
                null,
                response.ObservedAt,
                response.ValidUntil,
                []);

        var state = response.Status.Trim().ToLowerInvariant() switch
        {
            "operational" => LobbyHealthState.Operational,
            "degraded" => LobbyHealthState.Degraded,
            "unavailable" => LobbyHealthState.Unavailable,
            "maintenance" => LobbyHealthState.Maintenance,
            _ => LobbyHealthState.Unknown
        };

        var affected = response
            .Services
            .Where(s => !string.Equals(s.Status, "operational", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return new LobbyHealthSnapshot(
            state,
            response.DegradedReason,
            response.ObservedAt,
            response.ValidUntil,
            affected);
    }
}