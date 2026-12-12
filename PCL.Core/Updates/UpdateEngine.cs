using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

/// <summary>跨平台更新核心引擎：基于 APIv3 双签名清单管理检查、下载、验签、暂存、紧急撤回与重启安装状态机。</summary>
public sealed class UpdateEngine : IDisposable
{
    private readonly ApiV3Client _client;
    private readonly Func<string> _currentExecutablePathProvider;
    private readonly Func<int> _currentVersionCodeProvider;
    private readonly Func<string> _currentVersionNameProvider;
    private readonly UpdateArtifactDownloader _downloader;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private bool _disposed;
    private CancellationTokenSource? _downloadCts;

    public UpdateEngine(
        ApiV3Client? client = null,
        UpdateArtifactDownloader? downloader = null,
        UpdateTarget? target = null,
        UpdateChannel? initialChannel = null,
        Func<int>? currentVersionCodeProvider = null,
        Func<string>? currentVersionNameProvider = null,
        Func<string>? currentExecutablePathProvider = null)
    {
        _client = client ?? new ApiV3Client();
        _downloader = downloader ?? new UpdateArtifactDownloader();
        Target = target ?? UpdateTargetDetector.DetectCurrent();
        Channel = initialChannel ?? _ResolveDefaultChannel();
        _currentVersionCodeProvider = currentVersionCodeProvider ?? (() => Basics.VersionCode);
        _currentVersionNameProvider = currentVersionNameProvider ?? (() => Basics.VersionName);
        _currentExecutablePathProvider =
            currentExecutablePathProvider ?? (() => Basics.ExecutablePath);
        Snapshot = new UpdateSnapshot(UpdateStage.Idle, Target, Channel);

        _RestorePendingInstall();
    }

    public UpdateTarget Target { get; }

    public UpdateChannel Channel { get; private set; }

    public UpdateSnapshot Snapshot { get; private set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = null;
        _gate.Dispose();
    }

    public event EventHandler<UpdateSnapshot>? SnapshotChanged;

    public void SetChannel(UpdateChannel channel)
    {
        Channel = channel;
    }

    /// <summary>检查当前渠道是否有可用更新，自动完成双签名与防回滚验证。</summary>
    public async Task<UpdateSnapshot> CheckForUpdateAsync(
        UpdateChannel? channelOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (channelOverride is { } overrideChannel)
            Channel = overrideChannel;

        if (Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying)
            return Snapshot;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying)
                return Snapshot;

            if (Target.InstallMode == UpdateInstallMode.Unsupported)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Unsupported,
                        Target,
                        Channel,
                        Error: "当前平台或架构暂不支持 APIv3 更新"));

            var previousPending = _client.StateStore.GetPendingInstall() ?? Snapshot.PendingInstall;
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Checking, Target, Channel));

            var channelSlug = ApiV3Options.ToChannelSlug(Channel);
            var verified = await _FetchManifestWithFallbackAsync(channelSlug, cancellationToken)
                .ConfigureAwait(false);

            if (verified.Manifest.Paused)
            {
                _CleanupStagedPendingInstall(previousPending);
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Paused,
                        Target,
                        Channel,
                        IsStale: verified.IsStale));
            }

            var asset = verified.Manifest.Asset
                ?? throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.InvalidManifestFormat,
                    "正常发布清单缺少必需的 asset 对象");
            var release = new UpdateReleaseInfo(
                verified.Manifest.Deployment.Id,
                verified.Manifest.Deployment.Sequence,
                verified.Manifest.Deployment.ReleaseId,
                asset.Version.Channel,
                asset.Version.Name,
                asset.Version.Code,
                asset.FileName,
                asset.Format,
                asset.Sha256,
                asset.Size,
                asset.Downloads,
                asset.Patches,
                asset.Changelog,
                asset.ReleasedAt,
                verified.Manifest.Target.Delivery);

            if (!_IsNewerThanCurrent(release))
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.UpToDate,
                        Target,
                        Channel,
                        release,
                        IsStale: verified.IsStale));

            // 尝试拉取本地化发布说明（非关键路径，失败静默降级至 manifest.changelog）
            if (!string.IsNullOrWhiteSpace(release.ReleaseId))
                try
                {
                    var notes = await _client
                        .GetReleaseNotesAsync(
                            release.ReleaseId,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(notes.NotesMarkdown))
                        release = release with
                        {
                            LocalizedNotesMarkdown = notes.NotesMarkdown
                        };
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogWrapper.Debug("Update", $"拉取本地化更新日志失败，降级使用清单摘要：{ex.Message}");
                }

            // 若已有与目标部署一致的有效暂存更新，直接恢复 ReadyToInstall 状态
            var pending = _client.StateStore.GetPendingInstall();
            if (_IsValidPendingInstallFor(pending, release))
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.ReadyToInstall,
                        Target,
                        Channel,
                        release,
                        1d,
                        IsStale: verified.IsStale,
                        PendingInstall: pending));

            var stage = Target.SupportsInAppSelfUpdate
                ? UpdateStage.UpdateAvailable
                : UpdateStage.PackageManagerUpdateAvailable;

            return _SetSnapshot(
                new UpdateSnapshot(
                    stage,
                    Target,
                    Channel,
                    release,
                    IsStale: verified.IsStale));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Warn(ex, "Update", "检查 APIv3 更新失败");
            return _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.Failed,
                    Target,
                    Channel,
                    Error: ex.Message));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>下载、校验并暂存当前已发现的更新包。</summary>
    public async Task<UpdateSnapshot> DownloadAndStageAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Target.SupportsInAppSelfUpdate)
                return _SetSnapshot(
                    Snapshot with
                    {
                        Stage = UpdateStage.PackageManagerUpdateAvailable,
                        Error = "当前安装形态不支持应用内自更新"
                    });

            var release = Snapshot.Release;
            if (release is null)
                throw new InvalidOperationException("尚未检测到可下载的新版本");

            if (Snapshot.IsReadyToInstall
                && _IsValidPendingInstallFor(Snapshot.PendingInstall, release))
                return Snapshot;

            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _downloadCts.Token;

            _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.Downloading,
                    Target,
                    Channel,
                    release));

            var progress = new Progress<double>(value =>
            {
                var clamped = Math.Clamp(value, 0d, 1d);
                var stage = clamped >= 0.90d ? UpdateStage.Verifying : UpdateStage.Downloading;
                _SetSnapshot(
                    new UpdateSnapshot(
                        stage,
                        Target,
                        Channel,
                        release,
                        clamped));
            });

            var staged = await _downloader
                .DownloadAndStageAsync(
                    release,
                    Target,
                    currentExecutablePath: _currentExecutablePathProvider(),
                    progress: progress,
                    cancellationToken: token)
                .ConfigureAwait(false);

            var targetKey = AntiRollbackValidator.BuildTargetKey(
                ApiV3Options.ToChannelSlug(Channel),
                Target.Platform,
                Target.Arch,
                Target.PackageFormat);

            var pending = new ApiV3PendingInstallState
            {
                Channel = release.Channel,
                TargetKey = targetKey,
                DeploymentId = release.DeploymentId,
                DeploymentSequence = release.DeploymentSequence,
                VersionName = release.VersionName,
                VersionCode = release.VersionCode,
                InstallMode = Target.InstallMode.ToString(),
                StagedPath = staged.StagedPath,
                StagingRoot = staged.StagingRoot,
                StagedExecutablePath = staged.StagedExecutablePath,
                AssetSha256 = release.AssetSha256
            };

            _client.StateStore.SetPendingInstall(pending);

            return _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.ReadyToInstall,
                    Target,
                    Channel,
                    release,
                    1d,
                    PendingInstall: pending));
        }
        catch (OperationCanceledException)
        {
            return _SetSnapshot(
                Snapshot with
                {
                    Stage = Snapshot.Release is not null
                        ? UpdateStage.UpdateAvailable
                        : UpdateStage.Idle,
                    Progress = 0d
                });
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Update", "下载或校验更新失败");
            return _SetSnapshot(
                Snapshot with
                {
                    Stage = UpdateStage.Failed,
                    Progress = 0d,
                    Error = ex.Message
                });
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>生成更新作业文件并启动位于暂存区的新版可执行文件执行替换。</summary>
    public bool LaunchStagedUpdater(bool restartAfterUpdate)
    {
        var pending = Snapshot.PendingInstall ?? _client.StateStore.GetPendingInstall();
        if (pending is null || !File.Exists(pending.StagedExecutablePath))
        {
            LogWrapper.Warn("Update", "无法启动更新替换进程：暂存可执行文件不存在");
            return false;
        }

        var currentExe = _currentExecutablePathProvider();
        var targetPath = _ResolveInstallTargetPath(pending.InstallMode, currentExe);
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            LogWrapper.Warn("Update", "无法解析当前启动器的替换目标路径");
            return false;
        }

        var relaunchPath = _ResolveRelaunchTargetPath(pending.InstallMode, targetPath, currentExe);
        var job = new UpdateJobManifest
        {
            OldProcessId = Basics.CurrentProcessId,
            InstallMode = pending.InstallMode,
            TargetPath = targetPath,
            StagedPath = pending.StagedPath,
            StagingRoot = pending.StagingRoot,
            Restart = restartAfterUpdate,
            RelaunchPath = relaunchPath
        };

        var jobPath = Path.Combine(pending.StagingRoot, "update-job.json");
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job));

        var info = new ProcessStartInfo(pending.StagedExecutablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(pending.StagedExecutablePath)
                ?? pending.StagingRoot
        };
        info.ArgumentList.Add("--apply-update");
        info.ArgumentList.Add(jobPath);

        LogWrapper.Info(
            "Update",
            $"启动更新替换器：{pending.StagedExecutablePath} --apply-update {jobPath}");
        Process.Start(info);
        _client.StateStore.SetPendingInstall(null);
        return true;
    }

    /// <summary>获取简化的当前版本状态（供反馈与崩溃分析模块使用）。</summary>
    public async Task<UpdateVersionStatus> GetVersionStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var snap = Snapshot.Stage is UpdateStage.UpToDate
            or UpdateStage.UpdateAvailable
            or UpdateStage.PackageManagerUpdateAvailable
            or UpdateStage.ReadyToInstall
            or UpdateStage.Paused
            ? Snapshot
            : await CheckForUpdateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        return snap.Stage switch
        {
            UpdateStage.UpToDate => UpdateVersionStatus.Latest,
            UpdateStage.UpdateAvailable
                or UpdateStage.PackageManagerUpdateAvailable
                or UpdateStage.ReadyToInstall =>
                UpdateVersionStatus.NotLatest,
            UpdateStage.Paused => UpdateVersionStatus.Paused,
            _ => UpdateVersionStatus.Unknown
        };
    }

    private async Task<VerifiedManifestResult> _FetchManifestWithFallbackAsync(
        string channelSlug,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _client
                .GetVerifiedManifestAsync(
                    channelSlug,
                    Target.Platform,
                    Target.Arch,
                    Target.PackageFormat,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ApiV3Exception ex)
            when (!string.IsNullOrWhiteSpace(Target.FallbackCheckPackageFormat)
                  && (ex.StatusCode == HttpStatusCode.NotFound
                      || string.Equals(
                          ex.ErrorCode,
                          "TARGET_NOT_DIRECT",
                          StringComparison.OrdinalIgnoreCase)
                      || string.Equals(
                          ex.ErrorCode,
                          "TARGET_NOT_FOUND",
                          StringComparison.OrdinalIgnoreCase)))
        {
            // deb / rpm / macos-dmg 在 better-apiv3 尚未扩展 package_repo / appcast 前，
            // 回退至同平台同架构的 direct 签名清单仅用于版本检查。
            LogWrapper.Debug(
                "Update",
                $"目标 {Target.PackageFormat} 暂不支持直接清单（{ex.ErrorCode}），回退查询 {Target.FallbackCheckPackageFormat} 检查版本");
            return await _client
                .GetVerifiedManifestAsync(
                    channelSlug,
                    Target.Platform,
                    Target.Arch,
                    Target.FallbackCheckPackageFormat,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private bool _IsNewerThanCurrent(UpdateReleaseInfo release)
    {
        var currentCode = _currentVersionCodeProvider();
        if (release.VersionCode > 0 && currentCode > 0)
            if (release.VersionCode != currentCode)
                return release.VersionCode > currentCode;

        try
        {
            var currentVer = SemVer.Parse(_currentVersionNameProvider());
            var targetVer = SemVer.Parse(release.VersionName);
            return targetVer > currentVer;
        }
        catch
        {
            return release.VersionCode > currentCode;
        }
    }

    private void _RestorePendingInstall()
    {
        var pending = _client.StateStore.GetPendingInstall();
        if (pending is null)
            return;

        if (pending.VersionCode <= _currentVersionCodeProvider()
            || !File.Exists(pending.StagedExecutablePath))
        {
            _CleanupStagedPendingInstall();
            return;
        }

        Snapshot = new UpdateSnapshot(
            UpdateStage.ReadyToInstall,
            Target,
            Channel,
            Progress: 1d,
            PendingInstall: pending);
    }

    private bool _IsValidPendingInstallFor(
        ApiV3PendingInstallState? pending,
        UpdateReleaseInfo release)
    {
        return pending is not null
            && string.Equals(
                pending.DeploymentId,
                release.DeploymentId,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                pending.AssetSha256,
                release.AssetSha256,
                StringComparison.OrdinalIgnoreCase)
            && File.Exists(pending.StagedExecutablePath);
    }

    private void _CleanupStagedPendingInstall(ApiV3PendingInstallState? fallbackPending = null)
    {
        var pending = _client.StateStore.GetPendingInstall() ?? fallbackPending;
        _client.StateStore.SetPendingInstall(null);
        if (pending is null || string.IsNullOrWhiteSpace(pending.StagingRoot))
            return;

        try
        {
            if (Directory.Exists(pending.StagingRoot))
                Directory.Delete(pending.StagingRoot, true);
        }
        catch
        {
            // ignored
        }
    }

    private UpdateSnapshot _SetSnapshot(UpdateSnapshot snapshot)
    {
        Snapshot = snapshot;
        SnapshotChanged?.Invoke(this, snapshot);
        return snapshot;
    }

    private static string? _ResolveInstallTargetPath(
        string installMode,
        string currentExecutablePath)
    {
        return installMode switch
        {
            nameof(UpdateInstallMode.SingleFile) => Path.GetFullPath(currentExecutablePath),
            nameof(UpdateInstallMode.Directory) => Path.GetDirectoryName(
                Path.GetFullPath(currentExecutablePath)),
            nameof(UpdateInstallMode.MacAppBundle) => UpdateTargetDetector.ResolveMacAppBundlePath(
                currentExecutablePath),
            _ => null
        };
    }

    private static string _ResolveRelaunchTargetPath(
        string installMode,
        string targetPath,
        string currentExecutablePath)
    {
        return installMode switch
        {
            nameof(UpdateInstallMode.SingleFile) => targetPath,
            nameof(UpdateInstallMode.MacAppBundle) => targetPath,
            nameof(UpdateInstallMode.Directory) => Path.Combine(
                targetPath,
                Path.GetFileName(currentExecutablePath)),
            _ => currentExecutablePath
        };
    }

    private static UpdateChannel _ResolveDefaultChannel()
    {
        try
        {
            return Config.Update.UpdateChannel;
        }
        catch
        {
#if BETA
            return UpdateChannel.Beta;
#else
            return UpdateChannel.Release;
#endif
        }
    }
}