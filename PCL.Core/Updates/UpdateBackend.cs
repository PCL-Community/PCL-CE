using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.Core.Updates;

public sealed class UpdateBackend : IDisposable
{
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly IUpdateSource? _source;
    private readonly FileUpdateStateStore _stateStore;
    private readonly UpdateTarget _target;
    private CancellationTokenSource? _cancellation;
    private ReleaseChannel _channel;
    private bool _disposed;
    private UpdateArtifact? _lastArtifact;

    public UpdateBackend(
        UpdateTarget target,
        IUpdateSource? source,
        FileUpdateStateStore stateStore,
        ReleaseChannel initialChannel)
    {
        _target = target;
        _source = source;
        _stateStore = stateStore;
        _channel = initialChannel;

        _Restore();
    }

    public UpdateSnapshot Snapshot { get; private set; } = new(UpdateStage.Idle);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
        _operationGate.Dispose();
    }

    public event EventHandler<UpdateSnapshot>? SnapshotChanged;

    public async Task<UpdateSnapshot> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Stage is UpdateStage.Downloading
            or UpdateStage.Verifying
            or UpdateStage.ReadyToInstall)
            return Snapshot;

        try
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Snapshot;
        }

        try
        {
            if (Snapshot.Stage is UpdateStage.Downloading
                or UpdateStage.Verifying
                or UpdateStage.ReadyToInstall)
                return Snapshot;

            var pendingState = _stateStore.Load();
            if (Snapshot.IsReadyToInstall
                && pendingState is not null
                && !_IsCurrentOrOlder(pendingState.Version))
                return Snapshot;

            if (_source is null || !_source.IsAvailable(_target))
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Unsupported,
                        Error: "当前平台没有可用的更新源"));

            _SetSnapshot(new UpdateSnapshot(UpdateStage.Checking));

            var channel = _channel;
            var release = await _source
                .GetLatestAsync(
                    new UpdateRequest(_target, channel),
                    cancellationToken)
                .ConfigureAwait(false);

            if (release is null)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Failed,
                        Error: "更新源没有返回版本信息"));

            // TODO: APIv3 如果返回多个 artifact，需要按 target 和包类型选择；当前只取第一个。
            var artifact = release.Artifacts.FirstOrDefault();
            if (artifact is null)
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.Failed,
                        Error: "更新源没有返回可下载文件"));

            _lastArtifact = artifact;

            if (_IsLatest(release))
                return _SetSnapshot(
                    new UpdateSnapshot(
                        UpdateStage.UpToDate,
                        _ToVersion(release, channel),
                        release.Changelog,
                        SourceName: release.SourceName));

            return _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.UpdateAvailable,
                    _ToVersion(release, channel),
                    release.Changelog,
                    SourceName: release.SourceName));
        }
        catch (OperationCanceledException)
        {
            return _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle));
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "检查更新失败");
            return _SetSnapshot(
                new UpdateSnapshot(
                    UpdateStage.Failed,
                    Error: ex.Message));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task StartUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (Snapshot.Stage is UpdateStage.Downloading
            or UpdateStage.Verifying
            or UpdateStage.ReadyToInstall
            or UpdateStage.Installing)
            return;

        try
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            if (Snapshot.Stage is UpdateStage.Downloading
                or UpdateStage.Verifying
                or UpdateStage.ReadyToInstall
                or UpdateStage.Installing)
                return;

            var snapshot = Snapshot;
            if (snapshot.Version is null)
                throw new InvalidOperationException("当前没有可下载的更新");

            var artifact = _lastArtifact;
            if (artifact is null)
                throw new InvalidOperationException("更新源没有返回可下载文件");

            var fileName = _ValidateFileName(artifact.FileName);
            var updateRoot = Path.GetFullPath(
                Path.Combine(Paths.Temp, "Update"));
            var workDirectory = Path.Combine(
                updateRoot,
                Guid.NewGuid().ToString("N"));
            var output = Path.Combine(workDirectory, fileName);
            if (!Files.IsPathWithinDirectory(output, updateRoot))
                throw new InvalidOperationException("更新输出路径越界");

            _cancellation?.Dispose();
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cancellation.Token;

            _SetSnapshot(
                snapshot with
                {
                    Stage = UpdateStage.Downloading,
                    Progress = 0d,
                    Error = null
                });

            var progress = new Progress<double>(value =>
            {
                if (Snapshot.Stage == UpdateStage.Downloading)
                    _SetSnapshot(
                        Snapshot with
                        {
                            Progress = value
                        });
            });

            await UpdateDownloader
                .DownloadAsync(
                    artifact,
                    _target,
                    output,
                    progress,
                    token,
                    allowedRoot: updateRoot)
                .ConfigureAwait(false);

            var state = new UpdateState(
                UpdateStage.ReadyToInstall,
                snapshot.Version,
                artifact.Kind,
                output,
                artifact.Sha256);
            _stateStore.Save(state);

            _SetSnapshot(
                snapshot with
                {
                    Stage = UpdateStage.ReadyToInstall,
                    Progress = 1d,
                    Error = null
                });
        }
        catch (OperationCanceledException)
        {
            _SetSnapshot(
                Snapshot with
                {
                    Stage = UpdateStage.UpdateAvailable,
                    Progress = 0d
                });
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Update", "下载更新失败");
            _SetSnapshot(
                Snapshot with
                {
                    Stage = UpdateStage.Failed,
                    Error = ex.Message
                });
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _operationGate.Release();
        }
    }

    // TODO: Ed25519/签名校验、安装失败回滚和 macOS Sparkle 尚未接入。
    public Task<UpdateApplyResult> ApplyAsync(
        bool restart,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Stage is UpdateStage.Downloading or UpdateStage.Verifying)
            return Task.FromResult(
                new UpdateApplyResult(
                    false,
                    "更新正在下载，暂时无法安装"));

        if (!_operationGate.Wait(0))
            return Task.FromResult(
                new UpdateApplyResult(
                    false,
                    "更新系统正忙，请稍后重试"));

        try
        {
            var snapshot = Snapshot;
            var state = _stateStore.Load();
            if (state is null || !File.Exists(state.ArtifactPath))
            {
                _stateStore.Clear();
                _SetReadyFallback();
                return Task.FromResult(
                    new UpdateApplyResult(
                        false,
                        "更新文件不存在，请重新下载"));
            }

            if (_IsCurrentOrOlder(state.Version))
            {
                _stateStore.Clear();
                _SetReadyFallback();
                return Task.FromResult(
                    new UpdateApplyResult(
                        false,
                        "当前版本已经是最新版本"));
            }

            if (!string.IsNullOrWhiteSpace(state.Sha256)
                && !string.Equals(
                    Files.GetFileSha256(state.ArtifactPath),
                    state.Sha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                _stateStore.Clear();
                _SetReadyFallback();
                return Task.FromResult(
                    new UpdateApplyResult(
                        false,
                        "更新文件校验失败，请重新下载"));
            }

            try
            {
                _SetSnapshot(
                    snapshot with
                    {
                        Stage = UpdateStage.Installing
                    });

                var info = new ProcessStartInfo(state.ArtifactPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                info.ArgumentList.Add("update");
                info.ArgumentList.Add(Environment.ProcessId.ToString());
                info.ArgumentList.Add(Basics.ExecutablePath);
                info.ArgumentList.Add(state.ArtifactPath);
                info.ArgumentList.Add(restart ? "true" : "false");

                Process.Start(info);
                return Task.FromResult(new UpdateApplyResult(true));
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "Update", "启动更新程序失败");
                _SetSnapshot(
                    snapshot with
                    {
                        Stage = UpdateStage.Failed,
                        Error = ex.Message
                    });
                return Task.FromResult(new UpdateApplyResult(false, ex.Message));
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public void Cancel()
    {
        _cancellation?.Cancel();
    }

    public async Task SetChannelAsync(
        ReleaseChannel channel,
        CancellationToken cancellationToken = default)
    {
        Cancel();

        try
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            _channel = channel;
            _lastArtifact = null;
            _stateStore.Clear();
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void _Restore()
    {
        var state = _stateStore.Load();
        if (state is null) return;
        if (_IsCurrentOrOlder(state.Version))
        {
            _stateStore.Clear();
            return;
        }

        _SetSnapshot(
            new UpdateSnapshot(
                UpdateStage.ReadyToInstall,
                state.Version,
                Progress: 1d));
    }

    private void _SetReadyFallback()
    {
        if (Snapshot.Version is null)
        {
            _SetSnapshot(new UpdateSnapshot(UpdateStage.Idle));
            return;
        }

        _SetSnapshot(
            new UpdateSnapshot(
                UpdateStage.UpdateAvailable,
                Snapshot.Version,
                Snapshot.Changelog,
                SourceName: Snapshot.SourceName));
    }

    private UpdateSnapshot _SetSnapshot(UpdateSnapshot snapshot)
    {
        Snapshot = snapshot;
        SnapshotChanged?.Invoke(this, snapshot);
        return snapshot;
    }

    private static bool _IsLatest(UpdateRelease release)
    {
        if (release.VersionCode > 0 && Basics.VersionCode > 0)
            return Basics.VersionCode >= release.VersionCode;

        try
        {
            return SemVer.Parse(Basics.VersionName) >= SemVer.Parse(release.VersionName);
        }
        catch
        {
            return true;
        }
    }

    private static bool _IsCurrentOrOlder(UpdateVersion version)
    {
        if (version.Code > 0 && Basics.VersionCode > 0)
            return version.Code <= Basics.VersionCode;

        try
        {
            return SemVer.Parse(Basics.VersionName) >= SemVer.Parse(version.Name);
        }
        catch
        {
            return true;
        }
    }

    private static UpdateVersion _ToVersion(UpdateRelease release, ReleaseChannel channel)
    {
        return new UpdateVersion(release.VersionName, release.VersionCode, channel);
    }

    private static string _ValidateFileName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        return string.IsNullOrWhiteSpace(name)
            || !string.Equals(name, fileName, StringComparison.Ordinal)
            || fileName.IndexOfAny(['/', '\\']) >= 0
            || Path.IsPathRooted(fileName)
            || name is "." or ".."
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                ? throw new InvalidOperationException("更新文件名不合法")
                : name;
    }
}