using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Platform;

namespace PCL.Core.Updates;

/// <summary>当前安装形态对应的更新安装机制。</summary>
public enum UpdateInstallMode
{
    Unsupported = 0,
    SingleFile = 1,
    Directory = 2,
    MacAppBundle = 3,
    PackageManagerOnly = 4
}

/// <summary>更新状态机阶段。</summary>
public enum UpdateStage
{
    Idle = 0,
    Checking = 1,
    UpToDate = 2,
    Paused = 3,
    UpdateAvailable = 4,
    PackageManagerUpdateAvailable = 5,
    Downloading = 6,
    Verifying = 7,
    ReadyToInstall = 8,
    Failed = 9,
    Unsupported = 10,
    ManualInstall = 11,
    ReadOnlyLocation = 12,
    InvalidStaging = 13,
    InstallFailed = 14
}

/// <summary>供反馈与崩溃分析使用的精简版本状态。</summary>
public enum UpdateVersionStatus
{
    Unknown = 0,
    Latest = 1,
    NotLatest = 2,
    Paused = 3
}

/// <summary>运行环境对应的 APIv3 更新目标描述。</summary>
public sealed record UpdateTarget(
    string Platform,
    string Arch,
    string PackageFormat,
    UpdateInstallMode InstallMode,
    string? FallbackCheckPackageFormat = null,
    bool IsAppTranslocated = false)
{
    public bool SupportsInAppSelfUpdate =>
        InstallMode is UpdateInstallMode.SingleFile
            or UpdateInstallMode.Directory
            or UpdateInstallMode.MacAppBundle
        && !IsAppTranslocated;

    public bool SupportsMirrorChyan =>
        Platform == "windows"
        && InstallMode == UpdateInstallMode.SingleFile
        && Arch is "x64" or "arm64";

    public bool IsPackageManaged => InstallMode == UpdateInstallMode.PackageManagerOnly;

    public LauncherAutoUpdateBehavior ResolveUpdateMode(LauncherAutoUpdateBehavior configured)
    {
        return SupportsInAppSelfUpdate || configured == LauncherAutoUpdateBehavior.Disable
            ? configured
            : LauncherAutoUpdateBehavior.AnnounceOnly;
    }
}

/// <summary>通过 APIv3 验签后的目标版本详情。</summary>
public sealed record UpdateReleaseInfo(
    string DeploymentId,
    long DeploymentSequence,
    string? ReleaseId,
    string Channel,
    string VersionName,
    int VersionCode,
    string AssetFileName,
    string AssetFormat,
    string AssetSha256,
    long AssetSize,
    IReadOnlyList<string> Downloads,
    IReadOnlyList<ApiV3ManifestPatch> Patches,
    string FallbackChangelog,
    DateTimeOffset ReleasedAt,
    string TargetDelivery,
    string? LocalizedNotesMarkdown = null,
    string? Commit = null,
    IReadOnlyList<ApiV3ReleaseFile>? Files = null,
    IReadOnlyList<ApiV3FeedKey>? SparkleKeys = null,
    IReadOnlyList<RepositoryPackage>? RepositoryPackages = null,
    IReadOnlyList<string>? Repositories = null,
    string? NotesLocale = null,
    bool GitHubPublished = false,
    DateTimeOffset? ExpiresAt = null)
{
    public string EffectiveChangelog =>
        !string.IsNullOrWhiteSpace(LocalizedNotesMarkdown)
            ? LocalizedNotesMarkdown
            : FallbackChangelog;

    public string Description => GetDescription(EffectiveChangelog, Commit);

    public static string GetDescription(string? notes, string? commit = null)
    {
        const string start = "<summary>";
        const string end = "</summary>";
        if (string.IsNullOrWhiteSpace(notes)) return string.Empty;
        var text = notes.Trim();
        if (text.StartsWith(start, StringComparison.OrdinalIgnoreCase))
        {
            var close = text.IndexOf(end, start.Length, StringComparison.OrdinalIgnoreCase);
            return close < 0
                ? string.Empty
                : WebUtility.HtmlDecode(text[start.Length..close].Trim());
        }

        if (commit is { Length: 40 } && text == $"Commit {commit}") return string.Empty;
        foreach (var raw in text.AsSpan().EnumerateLines())
        {
            var line = raw.TrimStart();
            if (line is ['#' or '>' or '<' or '|', ..]
                or ['-' or '+' or '*', ' ' or '\t', ..]
                or ['!', '[', ..]
                or ['`', '`', '`', ..]
                or ['~', '~', '~', ..]
                or ['-', '-', '-', ..])
                return string.Empty;
            var number = line.IndexOfAnyExceptInRange('0', '9');
            if (number > 0 && line[number..] is ['.' or ')', ' ' or '\t', ..])
                return string.Empty;
        }

        return text;
    }
}

/// <summary>更新引擎实时状态快照。</summary>
public sealed record UpdateSnapshot(
    UpdateStage Stage,
    UpdateTarget? Target = null,
    UpdateChannel Channel = UpdateChannel.Release,
    UpdateReleaseInfo? Release = null,
    double Progress = 0d,
    string? Error = null,
    bool IsStale = false,
    SystemRepositoryStatus? RepositoryStatus = null,
    ApiV3PendingInstallState? PendingInstall = null,
    bool NativeReady = false,
    ApiV3ReleaseFile? ManualInstaller = null,
    bool InspectingRepository = false,
    bool VerificationFailed = false,
    UpdateReleaseInfo? UnavailableRelease = null)
{
    public bool IsReadyToInstall =>
        Stage == UpdateStage.ReadyToInstall && (PendingInstall is not null || NativeReady);

    public bool CanRetryInstall => Stage == UpdateStage.InstallFailed && PendingInstall is not null;

    public bool IsBusy =>
        Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Verifying;
}

/// <summary>传递给早启 <c>UpdateService --apply-update</c> 的任务清单。</summary>
public sealed record UpdateJobManifest
{
    [JsonPropertyName("oldProcessId")] public int OldProcessId { get; init; }

    [JsonPropertyName("installMode")] public required string InstallMode { get; init; }

    [JsonPropertyName("targetPath")] public required string TargetPath { get; init; }

    [JsonPropertyName("stagedPath")] public required string StagedPath { get; init; }

    [JsonPropertyName("stagingRoot")] public required string StagingRoot { get; init; }

    [JsonPropertyName("restart")] public bool Restart { get; init; }

    [JsonPropertyName("relaunchPath")] public string? RelaunchPath { get; init; }
}

/// <summary>多文件目录发行包内置的文件清单（<c>.install-manifest.json</c>），用于安全清理旧文件而不触碰用户数据。</summary>
public sealed record InstallManifest
{
    public const string FileName = ".install-manifest.json";

    [JsonPropertyName("files")] public IReadOnlyList<string> Files { get; init; } = [];
}