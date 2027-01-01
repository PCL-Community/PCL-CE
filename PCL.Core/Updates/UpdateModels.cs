using System;
using System.Collections.Generic;
using PCL.Core.ApiV3;

namespace PCL.Core.Updates;

public enum UpdateInstallMode
{
    Unsupported = 0,
    SingleFile = 1,
    Directory = 2,
    MacAppBundle = 3,
    PackageManagerOnly = 4
}

public sealed record UpdateTarget(
    string Platform,
    string Arch,
    string PackageFormat,
    UpdateInstallMode InstallMode)
{
    public bool SupportsInAppSelfUpdate => InstallMode == UpdateInstallMode.SingleFile;

    public bool SupportsMirrorChyan =>
        Platform == "windows"
        && InstallMode == UpdateInstallMode.SingleFile
        && Arch is "x64" or "arm64";
}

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
}
