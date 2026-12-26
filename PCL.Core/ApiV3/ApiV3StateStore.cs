using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using PCL.Core.App;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>单个 channel+target 维度的防回滚与缓存状态。</summary>
public sealed record ApiV3TargetState
{
    [JsonPropertyName("lastSequence")] public long LastSequence { get; init; }

    [JsonPropertyName("lastPublicationSequence")]
    public long LastPublicationSequence { get; init; }

    [JsonPropertyName("lastDeploymentId")] public string? LastDeploymentId { get; init; }

    [JsonPropertyName("lastETag")] public string? LastETag { get; init; }

    [JsonPropertyName("cachedManifestSha256")]
    public string? CachedManifestSha256 { get; init; }

    [JsonPropertyName("cachedManifestRawJson")]
    public string? CachedManifestRawJson { get; init; }

    [JsonPropertyName("cachedMlDsaSignature")]
    public string? CachedMlDsaSignature { get; init; }

    [JsonPropertyName("cachedRsaSignature")]
    public string? CachedRsaSignature { get; init; }

    [JsonPropertyName("isPaused")] public bool IsPaused { get; init; }

    [JsonPropertyName("lastCheckedAtUtc")] public DateTimeOffset LastCheckedAtUtc { get; init; }
}

/// <summary>已下载并完成验签与哈希校验、等待重启应用的更新状态。</summary>
public sealed record ApiV3PendingInstallState
{
    [JsonPropertyName("channel")] public required string Channel { get; init; }

    [JsonPropertyName("targetKey")] public required string TargetKey { get; init; }

    [JsonPropertyName("deploymentId")] public required string DeploymentId { get; init; }

    [JsonPropertyName("deploymentSequence")]
    public long DeploymentSequence { get; init; }

    [JsonPropertyName("versionName")] public required string VersionName { get; init; }

    [JsonPropertyName("versionCode")] public int VersionCode { get; init; }

    [JsonPropertyName("installMode")] public required string InstallMode { get; init; }

    [JsonPropertyName("stagedPath")] public required string StagedPath { get; init; }

    [JsonPropertyName("stagingRoot")] public required string StagingRoot { get; init; }

    [JsonPropertyName("stagedExecutablePath")]
    public required string StagedExecutablePath { get; init; }

    [JsonPropertyName("assetSha256")] public required string AssetSha256 { get; init; }
}

public sealed record ApiV3PersistedState
{
    [JsonPropertyName("targets")]
    public Dictionary<string, ApiV3TargetState> Targets { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("pendingInstall")]
    public ApiV3PendingInstallState? PendingInstall { get; init; }
}

/// <summary>APIv3 防回滚状态校验器。</summary>
public static class AntiRollbackValidator
{
    public static string BuildTargetKey(
        string channel,
        string platform,
        string arch,
        string packageFormat)
    {
        return $"{channel.Trim().ToLowerInvariant()}"
            + $":{platform.Trim().ToLowerInvariant()}"
            + $":{arch.Trim().ToLowerInvariant()}"
            + $":{packageFormat.Trim().ToLowerInvariant()}";
    }

    /// <summary>
    /// 校验清单序号单调性：
    /// <list type="bullet">
    ///     <item>禁止 <c>deployment.sequence</c> 回退；</item>
    ///     <item>
    ///     当 <c>deployment.sequence</c> 不变时（如清单过期续签），禁止
    ///     <c>deployment.publicationSequence</c> 回退；
    ///     </item>
    ///     <item>允许完全相同的 <c>(sequence, publicationSequence)</c>（重复拉取同一清单）。</item>
    /// </list>
    /// </summary>
    public static void Validate(ApiV3TargetState? previous, ApiV3Manifest incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ValidateSequence(
            previous,
            incoming.Deployment.Sequence,
            incoming.Deployment.PublicationSequence);
    }

    internal static void ValidateSequence(
        ApiV3TargetState? previous,
        long sequence,
        long publication)
    {
        if (previous is null) return;

        if (sequence < previous.LastSequence)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.RollbackDetected,
                $"检测到更新清单部署序号回滚：本地记录 sequence={previous.LastSequence}，收到 sequence={sequence}");

        if (sequence == previous.LastSequence
            && publication < previous.LastPublicationSequence)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.RollbackDetected,
                $"检测到更新清单发布序号回滚：本地记录 publicationSequence={previous.LastPublicationSequence}，收到 publicationSequence={publication}");
    }
}

/// <summary>APIv3 本地状态原子持久化存储（位于 <see cref="Paths.State" />）。</summary>
public sealed class ApiV3StateStore(string? stateFilePath = null)
{
    private static readonly JsonSerializerOptions _SerializerOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Lock _Sync = new();

    private readonly string _stateFilePath = string.IsNullOrWhiteSpace(stateFilePath)
        ? Path.Combine(Paths.State, "apiv3-state.json")
        : stateFilePath;

    public ApiV3PersistedState Load()
    {
        lock (_Sync)
        {
            try
            {
                var json = File.ReadAllText(_stateFilePath);
                var state =
                    JsonSerializer.Deserialize<ApiV3PersistedState>(json, _SerializerOptions);
                return state?.Targets is null ? new ApiV3PersistedState() : state;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new ApiV3PersistedState();
            }
            catch (JsonException ex)
            {
                LogWrapper.Debug(ex, "ApiV3", "本地 APIv3 状态格式错误，已重置为空状态");
                return new ApiV3PersistedState();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("无法读取本地更新状态", ex);
            }
        }
    }

    public ApiV3TargetState? GetTargetState(string targetKey)
    {
        var state = Load();
        return state.Targets.GetValueOrDefault(targetKey);
    }

    public void UpdateTargetState(string targetKey, ApiV3TargetState targetState)
    {
        lock (_Sync)
        {
            var state = Load();
            AntiRollbackValidator.ValidateSequence(
                state.Targets.GetValueOrDefault(targetKey),
                targetState.LastSequence,
                targetState.LastPublicationSequence);
            var targets = new Dictionary<string, ApiV3TargetState>(
                state.Targets,
                StringComparer.OrdinalIgnoreCase)
            {
                [targetKey] = targetState
            };
            _SaveLocked(
                state with
                {
                    Targets = targets
                });
        }
    }

    public ApiV3PendingInstallState? GetPendingInstall()
    {
        return Load().PendingInstall;
    }

    public void SetPendingInstall(ApiV3PendingInstallState? pendingInstall)
    {
        lock (_Sync)
        {
            var state = Load();
            if (pendingInstall is not null
                && (!state.Targets.TryGetValue(pendingInstall.TargetKey, out var target)
                    || target is null
                    || target.IsPaused
                    || target.LastDeploymentId != pendingInstall.DeploymentId
                    || target.LastSequence != pendingInstall.DeploymentSequence))
                throw new InvalidOperationException("更新部署已变更，请重新检查更新");

            _SaveLocked(
                state with
                {
                    PendingInstall = pendingInstall
                });
        }
    }

    internal void ClearPendingInstallIfMatches(ApiV3PendingInstallState pending)
    {
        lock (_Sync)
        {
            var state = Load();
            if (state.PendingInstall == pending)
                _SaveLocked(
                    state with
                    {
                        PendingInstall = null
                    });
        }
    }

    private void _SaveLocked(ApiV3PersistedState state)
    {
        var tempPath = $"{_stateFilePath}.tmp.{Guid.NewGuid():N}";
        try
        {
            var dir = Path.GetDirectoryName(_stateFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(state, _SerializerOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _stateFilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                LogWrapper.Debug(cleanup, "ApiV3", "删除临时更新状态文件失败");
            }

            throw new IOException("无法写入本地更新状态", ex);
        }
    }
}