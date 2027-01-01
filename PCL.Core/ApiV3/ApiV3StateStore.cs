using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>单个 channel+target 维度的防回滚与缓存状态。</summary>
public sealed record ApiV3TargetState
{
    [JsonPropertyName("delegation")] public byte[]? Delegation { get; init; }

    [JsonPropertyName("delegationRevision")]
    public int DelegationRevision { get; init; }

    [JsonPropertyName("policyHash")] public string? PolicyHash { get; init; }

    [JsonPropertyName("lastSequence")] public long LastSequence { get; init; }

    [JsonPropertyName("epoch")] public long Epoch { get; init; }

    [JsonPropertyName("policyVersion")] public long PolicyVersion { get; init; }

    [JsonPropertyName("channelId")] public Guid ChannelId { get; init; }

    [JsonPropertyName("payloadHash")] public string? PayloadHash { get; init; }

    [JsonPropertyName("lastDeploymentId")] public string? LastDeploymentId { get; init; }

    [JsonPropertyName("lastETag")] public string? LastETag { get; init; }

    [JsonPropertyName("envelope")] public byte[]? Envelope { get; init; }

    [JsonPropertyName("index")] public byte[]? Index { get; init; }

    [JsonPropertyName("isPaused")] public bool IsPaused { get; init; }

    [JsonPropertyName("lastCheckedAtUtc")] public DateTimeOffset LastCheckedAtUtc { get; init; }
}

/// <summary>已下载并完成验签与哈希校验、等待重启应用的更新状态。</summary>
public sealed record ApiV3PendingInstallState
{
    [JsonPropertyName("channel")] public required string Channel { get; init; }

    [JsonPropertyName("installationPath")] public required string InstallationPath { get; init; }

    [JsonPropertyName("targetKey")] public required string TargetKey { get; init; }

    [JsonPropertyName("deploymentId")] public required string DeploymentId { get; init; }

    [JsonPropertyName("deploymentSequence")]
    public long DeploymentSequence { get; init; }

    [JsonPropertyName("versionName")] public required string VersionName { get; init; }

    [JsonPropertyName("versionCode")] public int VersionCode { get; init; }

    [JsonPropertyName("commit")] public string? Commit { get; init; }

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

    [JsonPropertyName("pendingInstalls")]
    public List<ApiV3PendingInstallState> PendingInstalls { get; init; } = [];

    public ApiV3PendingInstallState? FindPendingInstall(string executablePath)
    {
        return PendingInstalls.FirstOrDefault(p => Files.ArePathsEqual(
            p.InstallationPath,
            executablePath));
    }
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

    internal static void Validate(ApiV3TargetState? previous, ApiV3TargetState incoming)
    {
        if (previous is null) return;
        if (previous.ChannelId != incoming.ChannelId
            || incoming.DelegationRevision < previous.DelegationRevision
            || (incoming.DelegationRevision == previous.DelegationRevision
                && previous.PolicyHash is not null
                && incoming.PolicyHash != previous.PolicyHash)
            || incoming.Epoch < previous.Epoch
            || incoming.PolicyVersion < previous.PolicyVersion
            || (incoming.Epoch == previous.Epoch
                && (incoming.LastSequence < previous.LastSequence
                    || (incoming.LastSequence == previous.LastSequence
                        && incoming.PayloadHash != previous.PayloadHash))))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.RollbackDetected,
                "频道声明序号回退或相同序号的内容发生变化");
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
        ? Path.Combine(Paths.State, "apiv3-channels.json")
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
                return state?.Targets is null || state.PendingInstalls is null
                    ? throw new JsonException()
                    : state;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new ApiV3PersistedState();
            }
            catch (JsonException ex)
            {
                throw new IOException("无法解析本地更新状态", ex);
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

    internal void CheckSequence(string targetKey, ApiV3TargetState incoming)
    {
        _CheckSequence(Load(), targetKey, incoming);
    }

    private static void _CheckSequence(
        ApiV3PersistedState state,
        string targetKey,
        ApiV3TargetState incoming)
    {
        AntiRollbackValidator.Validate(state.Targets.GetValueOrDefault(targetKey), incoming);
        if (incoming.ChannelId == Guid.Empty) return;
        foreach (
            var previous in state.Targets.Values
                .Where(previous => previous.ChannelId == incoming.ChannelId))
            AntiRollbackValidator.Validate(previous, incoming);
    }

    public void UpdateTargetState(
        string targetKey,
        ApiV3TargetState targetState,
        bool isRenewal = false)
    {
        lock (_Sync)
        {
            var state = Load();
            _CheckSequence(state, targetKey, targetState);
            var targets = new Dictionary<string, ApiV3TargetState>(
                state.Targets,
                StringComparer.OrdinalIgnoreCase)
            {
                [targetKey] = targetState
            };
            if (isRenewal
                && state.Targets.TryGetValue(targetKey, out var previous)
                && !previous.IsPaused
                && !targetState.IsPaused
                && previous.Epoch == targetState.Epoch
                && previous.PolicyVersion == targetState.PolicyVersion
                && previous.LastDeploymentId == targetState.LastDeploymentId
                && previous.Index is not null
                && previous.Index.AsSpan().SequenceEqual(targetState.Index))
                for (var i = 0; i < state.PendingInstalls.Count; i++)
                {
                    var pending = state.PendingInstalls[i];
                    if (pending.TargetKey == targetKey
                        && previous.LastDeploymentId == pending.DeploymentId
                        && previous.LastSequence == pending.DeploymentSequence)
                        state.PendingInstalls[i] = pending with
                        {
                            DeploymentSequence = targetState.LastSequence
                        };
                }

            _SaveLocked(
                state with
                {
                    Targets = targets
                });
        }
    }

    public ApiV3PendingInstallState? GetPendingInstall(string? executablePath = null)
    {
        return Load().FindPendingInstall(executablePath ?? Basics.ExecutablePath);
    }

    public void SetPendingInstall(ApiV3PendingInstallState pendingInstall)
    {
        lock (_Sync)
        {
            var state = Load();
            if (!Path.IsPathFullyQualified(pendingInstall.InstallationPath)
                || !state.Targets.TryGetValue(pendingInstall.TargetKey, out var target)
                || target is null
                || target.IsPaused
                || target.LastDeploymentId != pendingInstall.DeploymentId
                || target.LastSequence != pendingInstall.DeploymentSequence)
                throw new InvalidOperationException("更新部署已变更，请重新检查更新");

            state.PendingInstalls.RemoveAll(p => Files.ArePathsEqual(
                p.InstallationPath,
                pendingInstall.InstallationPath));
            if (state.PendingInstalls.Any(p => Files.ArePathsEqual(
                    p.StagingRoot,
                    pendingInstall.StagingRoot)))
                throw new InvalidOperationException("暂存目录已被其他安装使用");
            state.PendingInstalls.Add(pendingInstall);
            _SaveLocked(state);
        }
    }

    internal void ClearPendingInstallIfMatches(ApiV3PendingInstallState pending)
    {
        lock (_Sync)
        {
            var state = Load();
            if (state.PendingInstalls.Remove(pending))
                _SaveLocked(state);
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