using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

/// <summary>跨平台更新核心引擎：基于 APIv3 双签名清单管理检查、下载、验签、暂存、紧急撤回与重启安装状态机。</summary>
public sealed class UpdateEngine : IDisposable
{
    private readonly ApiV3Client _client;
    private readonly Func<string> _currentCommitProvider;
    private readonly Func<string> _currentExecutablePathProvider;
    private readonly Func<int> _currentVersionCodeProvider;
    private readonly Func<string> _currentVersionNameProvider;
    private readonly UpdateArtifactDownloader _downloader;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly INativeUpdateSession? _native;
    private readonly string _stagingParentDirectory;
    private CancellationTokenSource? _activeDownload;

    private bool _disposed;
    private UpdateReleaseInfo? _nativeRelease;

    public UpdateEngine(
        ApiV3Client? client = null,
        UpdateArtifactDownloader? downloader = null,
        UpdateTarget? target = null,
        UpdateChannel? initialChannel = null,
        Func<int>? currentVersionCodeProvider = null,
        Func<string>? currentVersionNameProvider = null,
        Func<string>? currentExecutablePathProvider = null,
        string? stagingParentDirectory = null,
        Func<string>? currentCommitProvider = null,
        INativeUpdateSession? native = null)
    {
        _client = client ?? new ApiV3Client();
        _downloader = downloader ?? new UpdateArtifactDownloader();
        _stagingParentDirectory = stagingParentDirectory ?? Path.Combine(Paths.Temp, "Update");
        Target = target ?? UpdateTargetDetector.DetectCurrent();
        _native = native
            ?? (Target.InstallMode == UpdateInstallMode.MacAppBundle
                ? ApplicationRuntime.GetService<INativeUpdateSession>()
                : null);
        Channel = initialChannel ?? _ResolveDefaultChannel();
        _currentVersionCodeProvider = currentVersionCodeProvider ?? (() => Basics.VersionCode);
        _currentCommitProvider = currentCommitProvider ?? (() => Basics.Metadata.Version.Commit);
        _currentVersionNameProvider = currentVersionNameProvider ?? (() => Basics.VersionName);
        _currentExecutablePathProvider =
            currentExecutablePathProvider ?? (() => Basics.ExecutablePath);
        Snapshot = new UpdateSnapshot(UpdateStage.Idle, Target, Channel);

        try
        {
            _RestorePendingInstall();
        }
        catch (IOException ex)
        {
            LogWrapper.Debug(ex, "Update", "恢复暂存更新失败");
            Snapshot = new UpdateSnapshot(UpdateStage.Failed, Target, Channel, Error: ex.Message);
        }
    }

    public UpdateTarget Target { get; }

    public UpdateChannel Channel { get; private set; }

    public UpdateSnapshot Snapshot { get; private set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        CancelNative();
        _lifetime.Dispose();
        if (_gate.Wait(0)) _gate.Dispose();
    }

    public event EventHandler<UpdateSnapshot>? SnapshotChanged;

    public void SetChannel(UpdateChannel channel)
    {
        if (!_gate.Wait(0))
            throw new InvalidOperationException("更新任务正在进行中");

        try
        {
            if (channel == Channel) return;
            _CleanupStagedPendingInstall();
            Channel = channel;
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>检查当前渠道是否有可用更新，自动完成双签名与防回滚验证。</summary>
    public async Task<UpdateSnapshot> CheckForUpdateAsync(
        UpdateChannel? channelOverride = null,
        CancellationToken cancellationToken = default)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetime.Token);
        cancellationToken = operation.Token;
        cancellationToken.ThrowIfCancellationRequested();
        if ((channelOverride is null || channelOverride == Channel)
            && Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying)
            return Snapshot;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (channelOverride is { } overrideChannel && Channel != overrideChannel)
            {
                _CleanupStagedPendingInstall();
                Channel = overrideChannel;
            }

            if (Target.InstallMode == UpdateInstallMode.Unsupported)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Unsupported,
                        Target,
                        Channel,
                        Error: "当前平台、架构或安装包类型暂不支持 APIv3 更新"));

            var previousPending = Snapshot.PendingInstall;
            var invalidDeployment = Snapshot.Stage == UpdateStage.InvalidStaging
                ? Snapshot.Release?.DeploymentId
                : null;
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Checking, Target, Channel));

            var channelSlug = ApiV3Options.ToChannelSlug(Channel);
            var verified = await _client
                .GetVerifiedManifestAsync(
                    channelSlug,
                    Target.Platform,
                    Target.Arch,
                    Target.FallbackCheckPackageFormat ?? Target.PackageFormat,
                    cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (verified.Release is not { } release)
            {
                _CleanupStagedPendingInstall(previousPending);
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Paused,
                        Target,
                        Channel,
                        IsStale: verified.IsStale));
            }

            var newer = _ShouldInstall(release);
            if (newer && !_CanReplaceInstallation())
            {
                CancelNative();
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.ReadOnlyLocation,
                        Target,
                        Channel,
                        release,
                        IsStale: verified.IsStale));
            }

            if (_nativeRelease is not null)
            {
                if (newer
                    && _nativeRelease.ReleaseId == release.ReleaseId
                    && _nativeRelease.AssetSha256 == release.AssetSha256)
                    return _SetSnapshot(
                        new UpdateSnapshot(
                            UpdateStage.ReadyToInstall,
                            Target,
                            Channel,
                            release,
                            1d,
                            IsStale: verified.IsStale,
                            NativeReady: true));
                CancelNative();
            }

            SystemRepositoryStatus? repositoryStatus = null;
            if (Target.IsPackageManaged)
            {
                var repository = Target.PackageFormat == "deb" ? "apt" : "rpm";
                var package = release.RepositoryPackages?.SingleOrDefault(pkg =>
                    pkg.Repository == repository && pkg.IsOfficialSource(_client.Options));
                if (ApplicationRuntime.GetService<ISystemRepository>() is { } system)
                    try
                    {
                        _SetSnapshot(
                            Snapshot with
                            {
                                InspectingRepository = true
                            });
                        repositoryStatus = await system
                            .InspectAsync(
                                Target.PackageFormat,
                                verified.IsStale ? null : package,
                                !newer,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        LogWrapper.Debug(ex, "Update", "无法读取系统软件源");
                        repositoryStatus = new SystemRepositoryStatus(RepositoryAction.Unknown);
                    }

                if (package is null)
                    return _SetSnapshot(
                        new UpdateSnapshot(
                            UpdateStage.Unsupported,
                            Target,
                            Channel,
                            IsStale: verified.IsStale,
                            RepositoryStatus: repositoryStatus,
                            UnavailableRelease: newer ? release : null));
            }

            var pending = _client.StateStore.GetPendingInstall(_currentExecutablePathProvider());
            if (pending is not null && (!newer || !_IsValidPendingInstallFor(pending, release)))
            {
                if (newer && _MatchesRelease(pending, release))
                    invalidDeployment = release.DeploymentId;
                _CleanupStagedPendingInstall(pending);
                pending = null;
            }

            if (!newer)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.UpToDate,
                        Target,
                        Channel,
                        release,
                        IsStale: verified.IsStale,
                        RepositoryStatus: repositoryStatus));

            // 尝试拉取本地化发布说明（非关键路径，失败静默降级至 manifest.changelog）
            if (!string.IsNullOrWhiteSpace(release.ReleaseId))
                try
                {
                    var locale = LocalizationService.CurrentLanguage.Code;
                    var notes = await _client
                        .GetReleaseNotesAsync(
                            release.ReleaseId,
                            locale,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (notes.Version == release.VersionName
                        && notes.VersionCode == release.VersionCode)
                        release = release with
                        {
                            LocalizedNotesMarkdown = notes.NotesMarkdown,
                            NotesLocale = locale,
                            GitHubPublished = notes.GitHubPublished
                        };
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    LogWrapper.Debug("Update", $"拉取本地化更新日志失败，降级使用清单摘要：{ex.Message}");
                }

            cancellationToken.ThrowIfCancellationRequested();
            if (pending is not null)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        _PendingStage(pending),
                        Target,
                        Channel,
                        release,
                        1d,
                        IsStale: verified.IsStale,
                        PendingInstall: pending));

            if (invalidDeployment == release.DeploymentId)
                return _SetSnapshot(
                    new UpdateSnapshot(UpdateStage.InvalidStaging, Target, Channel, release));

            if (Target.SupportsInAppSelfUpdate && _SparkleArchive(release) is { } archive)
            {
                var build = _native?.CurrentBuild ?? 0;
                if (!long.TryParse(
                        archive.SparkleVersion,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var candidate)
                    || candidate <= 0)
                    throw new InvalidDataException("无效的 macOS 构建号");
                if (build <= 0 || candidate <= build)
                {
                    var installer = release.Files?.SingleOrDefault(f =>
                        f.Publish
                        && f.Url is not null
                        && f.Name == Path.ChangeExtension(archive.Name, "dmg"));
                    return _SetSnapshot(
                        new UpdateSnapshot(
                            UpdateStage.ManualInstall,
                            Target,
                            Channel,
                            release,
                            IsStale: verified.IsStale,
                            ManualInstaller: installer));
                }
            }

            var stage = Target.SupportsInAppSelfUpdate
                ? UpdateStage.UpdateAvailable
                : UpdateStage.PackageManagerUpdateAvailable;

            return _SetSnapshot(
                new UpdateSnapshot(
                    stage,
                    Target,
                    Channel,
                    release,
                    IsStale: verified.IsStale,
                    RepositoryStatus: repositoryStatus));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            CancelNative();
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
            throw;
        }
        catch (ApiV3SecurityException ex) when (ex.Kind == ApiV3SecurityFailureKind.TargetMismatch)
        {
            return _DiscardUnsupportedTarget();
        }
        catch (Exception ex)
        {
            CancelNative();
            LogWrapper.Debug(ex, "Update", "检查 APIv3 更新失败");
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
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetime.Token);
        var token = operation.Token;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        _activeDownload = operation;
        var initial = Snapshot;
        try
        {
            if (!_CanReplaceInstallation())
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.ReadOnlyLocation,
                        Target,
                        Channel,
                        Snapshot.Release));
            if (!Target.SupportsInAppSelfUpdate)
                return _SetSnapshot(
                    Snapshot with
                    {
                        Stage = Snapshot.Stage == UpdateStage.PackageManagerUpdateAvailable
                            ? UpdateStage.PackageManagerUpdateAvailable
                            : UpdateStage.Unsupported,
                        Error = "当前安装形态不支持应用内自更新"
                    });

            if (Snapshot.IsReadyToInstall)
            {
                _ValidateStagedInstall();
                return Snapshot;
            }

            var release = Snapshot.Release;
            if (release is null
                || Snapshot.Stage is not (UpdateStage.UpdateAvailable
                    or UpdateStage.Failed
                    or UpdateStage.InvalidStaging
                    or UpdateStage.ManualInstall)
                || !_ShouldInstall(release)
                || release.Channel != ApiV3Options.ToChannelSlug(Channel))
                return Snapshot;

            if (ApiV3Options.InstalledChannel(_currentVersionNameProvider()) != Channel)
                release = release with
                {
                    Patches = []
                };
            _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.Downloading,
                    Target,
                    Channel,
                    release));

            var progress = new DownloadProgress(value =>
            {
                var clamped = Math.Clamp(value, 0d, 1d);
                var stage = clamped >= 0.90d ? UpdateStage.Verifying : UpdateStage.Downloading;
                if (Snapshot.Stage == stage
                    && (int)(Snapshot.Progress * 100) == (int)(clamped * 100))
                    return;

                _SetSnapshot(
                    new UpdateSnapshot(
                        stage,
                        Target,
                        Channel,
                        release,
                        clamped));
            });

            if (initial.ManualInstaller is { } dmg)
            {
                var root = Directory.CreateDirectory(
                    Path.Combine(_stagingParentDirectory, $"dmg-{Guid.NewGuid():N}"));
                var opened = false;
                try
                {
                    var destination = Path.Combine(root.FullName, dmg.Name);
                    await _downloader
                        .DownloadInstallerAsync(dmg, destination, progress, token)
                        .ConfigureAwait(false);
                    var latest = await _ConfirmReleaseAsync(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (latest?.ReleaseId != release.ReleaseId
                        || latest?.Files?.Contains(dmg) != true)
                        return _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
                    ApplicationRuntime.GetRequiredService<IShellLauncher>().OpenPath(destination);
                    opened = true;
                    return _SetSnapshot(
                        initial with
                        {
                            Error = null,
                            VerificationFailed = false
                        });
                }
                finally
                {
                    if (!opened)
                        try
                        {
                            root.Delete(true);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            LogWrapper.Debug(ex, "Update", "清理临时安装包失败");
                        }
                }
            }

            if (initial.Stage == UpdateStage.ManualInstall) return _SetSnapshot(initial);
            if (_SparkleArchive(release) is not null)
            {
                if (_native is null) throw new InvalidOperationException("此安装不支持 Sparkle 更新");
                var request = await _client
                    .GetSparkleFeedAsync(release, Target.Arch, token)
                    .ConfigureAwait(false);
                await _native.PrepareAsync(request, progress, token).ConfigureAwait(false);
                _nativeRelease = release;
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.ReadyToInstall,
                        Target,
                        Channel,
                        release,
                        1d,
                        NativeReady: true));
            }

            var staged = await _downloader
                .DownloadAndStageAsync(
                    release,
                    Target,
                    _stagingParentDirectory,
                    _currentExecutablePathProvider(),
                    progress,
                    token)
                .ConfigureAwait(false);

            var targetKey = AntiRollbackValidator.BuildTargetKey(
                ApiV3Options.ToChannelSlug(Channel),
                Target.Platform,
                Target.Arch,
                Target.PackageFormat);

            var pending = new ApiV3PendingInstallState
            {
                InstallationPath = Path.GetFullPath(_currentExecutablePathProvider()),
                Channel = release.Channel,
                TargetKey = targetKey,
                DeploymentId = release.DeploymentId,
                DeploymentSequence = release.DeploymentSequence,
                VersionName = release.VersionName,
                VersionCode = release.VersionCode,
                Commit = release.Commit,
                InstallMode = Target.InstallMode.ToString(),
                StagedPath = staged.StagedPath,
                StagingRoot = staged.StagingRoot,
                StagedExecutablePath = staged.StagedExecutablePath,
                AssetSha256 = release.AssetSha256
            };

            try
            {
                token.ThrowIfCancellationRequested();
                _client.StateStore.SetPendingInstall(pending);
            }
            catch (InvalidOperationException ex)
            {
                _DeleteStagedFiles(pending);
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Failed,
                        Target,
                        Channel,
                        Error: ex.Message));
            }
            catch
            {
                _DeleteStagedFiles(pending);
                throw;
            }

            return _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.ReadyToInstall,
                    Target,
                    Channel,
                    release,
                    1d,
                    PendingInstall: pending));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _SetSnapshot(initial);
            if (cancellationToken.IsCancellationRequested
                || _lifetime.IsCancellationRequested) throw;
            return Snapshot;
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Update", "下载或校验更新失败");
            var verificationFailed = ex is InvalidDataException
                or ApiV3SecurityException
                or InvalidOperationException
                {
                    InnerException: InvalidDataException or ApiV3SecurityException
                };
            if (initial.Stage == UpdateStage.ManualInstall)
                return _SetSnapshot(
                    initial with
                    {
                        Error = ex.Message,
                        VerificationFailed = verificationFailed
                    });
            return _SetSnapshot(
                Snapshot with
                {
                    Stage = UpdateStage.Failed,
                    Progress = 0d,
                    Error = ex.Message,
                    VerificationFailed = verificationFailed
                });
        }
        finally
        {
            _activeDownload = null;
            _gate.Release();
        }
    }

    public void CancelDownload()
    {
        try
        {
            Volatile.Read(ref _activeDownload)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal Task StopNativeAsync()
    {
        CancelDownload();
        CancelNative();
        return _native?.CancellationCompleted ?? Task.CompletedTask;
    }

    internal void CancelNative()
    {
        _nativeRelease = null;
        _native?.Cancel();
    }

    private ApiV3ReleaseFile? _SparkleArchive(UpdateReleaseInfo release)
    {
        return Target.InstallMode == UpdateInstallMode.MacAppBundle
            ? release.Files?.SingleOrDefault(f => f.Sparkle && f.Name == release.AssetFileName)
            : null;
    }

    private async Task<UpdateReleaseInfo?> _ConfirmReleaseAsync(CancellationToken token)
    {
        var result = await _client
            .GetVerifiedManifestAsync(
                ApiV3Options.ToChannelSlug(Channel),
                Target.Platform,
                Target.Arch,
                Target.PackageFormat,
                token,
                true)
            .ConfigureAwait(false);
        if (result.IsStale || result.FromCache)
            throw new InvalidOperationException("无法确认当前发布状态");
        return result.Release;
    }

    private bool _CanReplaceInstallation()
    {
        if (Target.InstallMode is UpdateInstallMode.PackageManagerOnly
            or UpdateInstallMode.Unsupported) return true;
        if (Target.IsAppTranslocated) return false;
        var path = _ResolveInstallTargetPath(
            Target.InstallMode.ToString(),
            _currentExecutablePathProvider());
        return path is not null
            && Path.GetDirectoryName(path) is { } parent
            && Directories.CanWrite(parent)
            && (Target.InstallMode != UpdateInstallMode.Directory || Directories.CanWrite(path))
            && (Target.InstallMode != UpdateInstallMode.SingleFile
                || new FileInfo(path) is { Exists: true, IsReadOnly: false });
    }

    public async Task<bool> LaunchStagedUpdaterAsync(
        bool restartAfterUpdate,
        CancellationToken token = default)
    {
        if (!await _gate.WaitAsync(0, token).ConfigureAwait(false)) return false;
        try
        {
            var snapshot = Snapshot;
            if (!snapshot.IsReadyToInstall && !snapshot.CanRetryInstall) return false;
            var current = await _ConfirmReleaseAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var pending = _client.StateStore.GetPendingInstall(_currentExecutablePathProvider());
            if (current is null
                || !_ShouldInstall(current)
                || (snapshot.NativeReady
                    ? _nativeRelease is not { } ready
                    || ready.ReleaseId != current.ReleaseId
                    || ready.AssetSha256 != current.AssetSha256
                    || _SparkleArchive(ready) != _SparkleArchive(current)
                    : pending is null
                    || snapshot.PendingInstall?.StagingRoot != pending.StagingRoot
                    || !_MatchesRelease(pending, current)))
            {
                _CleanupStagedPendingInstall(snapshot.PendingInstall);
                _SetSnapshot(
                    new UpdateSnapshot(
                        current is null ? UpdateStage.Paused : UpdateStage.Idle,
                        Target,
                        Channel));
                return false;
            }

            if (!_CanReplaceInstallation())
            {
                CancelNative();
                _SetSnapshot(
                    new UpdateSnapshot(UpdateStage.ReadOnlyLocation, Target, Channel, current));
                return false;
            }

            if (snapshot.NativeReady)
            {
                var applied = await _native!.InstallAsync(restartAfterUpdate).ConfigureAwait(false);
                _nativeRelease = null;
                _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
                return applied;
            }

            _SetSnapshot(
                snapshot with
                {
                    PendingInstall = pending,
                    Release = current
                });
            return _LaunchStagedUpdater(restartAfterUpdate);
        }
        catch (ApiV3SecurityException ex) when (ex.Kind == ApiV3SecurityFailureKind.TargetMismatch)
        {
            _DiscardUnsupportedTarget();
            return false;
        }
        catch
        {
            if (Snapshot.NativeReady)
            {
                CancelNative();
                _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private UpdateSnapshot _DiscardUnsupportedTarget()
    {
        _CleanupStagedPendingInstall();
        return _SetSnapshot(new UpdateSnapshot(UpdateStage.Unsupported, Target, Channel));
    }

    private ApiV3PendingInstallState? _ValidateStagedInstall()
    {
        var snapshot = Snapshot;
        var pending = snapshot.PendingInstall;
        if (pending is null) return null;
        var state = _client.StateStore.Load();
        if (state.FindPendingInstall(_currentExecutablePathProvider()) == pending
            && _RestorableRelease(pending, state) is { } release
            && _IsValidPendingInstallFor(pending, release))
            return pending;

        _SetSnapshot(
            new UpdateSnapshot(UpdateStage.InvalidStaging, Target, Channel, snapshot.Release));
        _CleanupStagedPendingInstall(pending);
        return null;
    }

    private bool _LaunchStagedUpdater(bool restartAfterUpdate)
    {
        var pending = _ValidateStagedInstall();
        if (pending is null) return false;

        var currentExe = _currentExecutablePathProvider();
        var targetPath = _ResolveInstallTargetPath(pending.InstallMode, currentExe);
        if (!Files.ArePathsEqual(pending.InstallationPath, currentExe)
            || string.IsNullOrWhiteSpace(targetPath))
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
        using var process = Process.Start(info);
        if (process is null) return false;

        _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle, Target, Channel));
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
            or UpdateStage.ReadOnlyLocation
            ? Snapshot
            : await CheckForUpdateAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        return snap.Stage switch
        {
            UpdateStage.UpToDate => UpdateVersionStatus.Latest,
            UpdateStage.InvalidStaging
                or UpdateStage.InstallFailed
                or UpdateStage.UpdateAvailable
                or UpdateStage.ManualInstall
                or UpdateStage.ReadOnlyLocation
                or UpdateStage.PackageManagerUpdateAvailable
                or UpdateStage.ReadyToInstall =>
                UpdateVersionStatus.NotLatest,
            UpdateStage.Paused => UpdateVersionStatus.Paused,
            _ => UpdateVersionStatus.Unknown
        };
    }

    private bool _ShouldInstall(UpdateReleaseInfo release)
    {
        var currentVersion = _currentVersionNameProvider();
        if (ApiV3Options.InstalledChannel(currentVersion) != Channel) return true;
        if (Channel == UpdateChannel.Nightly)
        {
            var currentCommit = _currentCommitProvider();
            if (!ApiV3Options.MatchesNightlyCommit(currentVersion, currentCommit))
                throw new InvalidDataException("当前开发版的提交标识缺失或与版本不匹配");
            return release.Commit != currentCommit;
        }

        var currentCode = _currentVersionCodeProvider();
        if (release.VersionCode > 0 && currentCode > 0 && release.VersionCode != currentCode)
            return release.VersionCode > currentCode;
        try
        {
            return SemVer.Parse(release.VersionName) > SemVer.Parse(currentVersion);
        }
        catch
        {
            return release.VersionCode > currentCode;
        }
    }

    private void _RestorePendingInstall()
    {
        var state = _client.StateStore.Load();
        var pending = state.FindPendingInstall(_currentExecutablePathProvider());
        if (pending is null)
            return;

        if (File.Exists(Path.Combine(pending.StagingRoot, "update-completed.json"))
            || _RestorableRelease(pending, state) is not { } release)
        {
            _CleanupStagedPendingInstall(pending);
            return;
        }

        if (!_IsValidPendingInstallFor(pending, release))
        {
            _CleanupStagedPendingInstall(pending);
            Snapshot = new UpdateSnapshot(UpdateStage.InvalidStaging, Target, Channel, release);
            return;
        }

        Snapshot = new UpdateSnapshot(
            _CanReplaceInstallation() ? _PendingStage(pending) : UpdateStage.ReadOnlyLocation,
            Target,
            Channel,
            release,
            1d,
            PendingInstall: pending);
    }

    private static UpdateStage _PendingStage(ApiV3PendingInstallState pending)
    {
        return File.Exists(Path.Combine(pending.StagingRoot, UpdateService.FailedJob))
            ? UpdateStage.InstallFailed
            : UpdateStage.ReadyToInstall;
    }

    private bool _HasStagedFiles(ApiV3PendingInstallState pending)
    {
        var channel = ApiV3Options.ToChannelSlug(Channel);
        var key = AntiRollbackValidator.BuildTargetKey(
            channel,
            Target.Platform,
            Target.Arch,
            Target.PackageFormat);
        if (!Target.SupportsInAppSelfUpdate
            || !Files.ArePathsEqual(pending.InstallationPath, _currentExecutablePathProvider())
            || pending.Channel != channel
            || pending.TargetKey != key
            || pending.InstallMode != Target.InstallMode.ToString()
            || !_IsStagingDirectory(pending)
            || !File.Exists(pending.StagedExecutablePath)
            || !Files.IsPathWithinDirectory(pending.StagedExecutablePath, pending.StagingRoot)
            || !Files.IsPathWithinDirectory(pending.StagedPath, pending.StagingRoot))
            return false;
        return Target.InstallMode == UpdateInstallMode.SingleFile
            ? Files.ArePathsEqual(pending.StagedPath, pending.StagedExecutablePath)
            : Files.IsPathWithinDirectory(pending.StagedExecutablePath, pending.StagedPath);
    }

    private UpdateReleaseInfo? _RestorableRelease(
        ApiV3PendingInstallState pending,
        ApiV3PersistedState state)
    {
        if (!state.Targets.TryGetValue(pending.TargetKey, out var targetState)
            || targetState is null
            || targetState.IsPaused
            || targetState.LastDeploymentId != pending.DeploymentId
            || targetState.LastSequence != pending.DeploymentSequence)
            return null;

        var verified = _client.VerifyCachedManifest(
                targetState,
                pending.Channel,
                Target.Platform,
                Target.Arch,
                Target.PackageFormat)
            ?.Release;
        if (verified is null || !_MatchesRelease(pending, verified)) return null;
        try
        {
            return _ShouldInstall(verified) ? verified : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private bool _IsStagingDirectory(ApiV3PendingInstallState pending)
    {
        return IsStagingDirectory(
            pending.StagingRoot,
            _stagingParentDirectory,
            pending.DeploymentId);
    }

    internal static bool IsStagingDirectory(
        string path,
        string parentDirectory,
        string? deploymentId = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        var root = new DirectoryInfo(path);
        var split = root.Name.LastIndexOf('-');
        return split > 0
            && root.Parent is { } parent
            && Files.ArePathsEqual(parent.FullName, parentDirectory)
            && !root.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && (deploymentId is null || root.Name[..split] == deploymentId)
            && Guid.TryParseExact(root.Name.AsSpan(split + 1), "N", out _);
    }

    private bool _IsValidPendingInstallFor(
        ApiV3PendingInstallState pending,
        UpdateReleaseInfo release)
    {
        return _MatchesRelease(pending, release)
            && _HasStagedFiles(pending)
            && UpdateArtifactDownloader.MatchesStagedArtifact(
                new StagedUpdateArtifact(
                    pending.StagingRoot,
                    pending.StagedPath,
                    pending.StagedExecutablePath),
                release,
                Target);
    }

    private static bool _MatchesRelease(
        ApiV3PendingInstallState pending,
        UpdateReleaseInfo release)
    {
        return pending.DeploymentSequence == release.DeploymentSequence
            && pending.VersionCode == release.VersionCode
            && pending.VersionName == release.VersionName
            && pending.Commit == release.Commit
            && string.Equals(
                pending.DeploymentId,
                release.DeploymentId,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                pending.AssetSha256,
                release.AssetSha256,
                StringComparison.OrdinalIgnoreCase);
    }

    private void _CleanupStagedPendingInstall(ApiV3PendingInstallState? fallbackPending = null)
    {
        CancelNative();
        var pending = fallbackPending
            ?? _client.StateStore.GetPendingInstall(_currentExecutablePathProvider());
        if (pending is null
            || !Files.ArePathsEqual(pending.InstallationPath, _currentExecutablePathProvider()))
            return;
        try
        {
            _client.StateStore.ClearPendingInstallIfMatches(pending);
        }
        finally
        {
            _DeleteStagedFiles(pending);
        }
    }

    private void _DeleteStagedFiles(ApiV3PendingInstallState pending)
    {
        try
        {
            if (_IsStagingDirectory(pending))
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
        if (Basics.IsDotnetHost(currentExecutablePath)) return null;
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

    private static string? _ResolveRelaunchTargetPath(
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
            _ => null
        };
    }

    private static UpdateChannel _ResolveDefaultChannel()
    {
        try
        {
            return ApiV3Options.SelectedChannel;
        }
        catch
        {
            return ApiV3Options.InstalledChannel(Basics.VersionName);
        }
    }

    private sealed class DownloadProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value)
        {
            report(value);
        }
    }
}