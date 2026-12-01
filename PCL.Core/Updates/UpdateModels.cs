using System.Collections.Generic;

namespace PCL.Core.Updates;

public enum UpdateOs
{
    Windows,
    Linux,
    MacOs
}

public enum UpdateArch
{
    X64,
    Arm64
}

public enum UpdatePackageKind
{
    Portable,
    Deb,
    Rpm,
    MacOsApp,
    Unknown
}

public enum ReleaseChannel
{
    Release,
    Beta,
    Nightly
}

// TODO: APIv3 确定后，再确认是否需要 installer/appcast 类型。
public enum UpdateArtifactKind
{
    SingleFile,
    ZipSingleFile,
    TarGz
}

public enum UpdateStage
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Verifying,
    ReadyToInstall,
    Installing,
    Failed,
    Unsupported
}

public sealed record UpdateTarget(
    UpdateOs Os,
    UpdateArch Arch,
    UpdatePackageKind PackageKind);

public sealed record UpdatePatch(
    string OldSha256,
    string NewSha256,
    IReadOnlyList<string> Urls);

public sealed record UpdateArtifact(
    UpdateArtifactKind Kind,
    string FileName,
    IReadOnlyList<string> Urls,
    IReadOnlyList<UpdatePatch> Patches,
    long Size,
    string Sha256);

public sealed record UpdateVersion(
    string Name,
    int Code,
    ReleaseChannel Channel);

public sealed record UpdateRelease(
    string VersionName,
    int VersionCode,
    string Changelog,
    IReadOnlyList<UpdateArtifact> Artifacts,
    string SourceName);

public sealed record UpdateRequest(
    UpdateTarget Target,
    ReleaseChannel Channel);

public sealed record UpdateSnapshot(
    UpdateStage Stage,
    UpdateVersion? Version = null,
    string? Changelog = null,
    double Progress = 0d,
    string? Error = null,
    string? SourceName = null)
{
    public bool IsReadyToInstall => Stage == UpdateStage.ReadyToInstall;

    public bool HasUpdate =>
        Stage is UpdateStage.UpdateAvailable
            or UpdateStage.Downloading
            or UpdateStage.Verifying
            or UpdateStage.ReadyToInstall
            or UpdateStage.Installing;
}

public sealed record UpdateState(
    UpdateStage Stage,
    UpdateVersion Version,
    UpdateArtifactKind ArtifactKind,
    string ArtifactPath,
    string? Sha256);