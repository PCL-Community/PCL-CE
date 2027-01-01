using System.Runtime.InteropServices;
using PCL.Core.Platform;

namespace PCL.Platform;

internal sealed partial class MacOsUpdateSession : INativeUpdateSession
{
    private const string Library = "libPclSparkle.dylib";

    private static MacOsUpdateSession? _active;
    private IProgress<double>? _progress;

    private TaskCompletionSource? _ready;
    private TaskCompletionSource? _stopping;

    private static IUiDispatcher Dispatcher =>
        ApplicationRuntime.GetRequiredService<IUiDispatcher>();

    public Task CancellationCompleted => _stopping?.Task ?? Task.CompletedTask;

    public long CurrentBuild =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, Library))
            ? _CurrentBuild()
            : 0;

    public async Task PrepareAsync(
        NativeUpdateRequest request,
        IProgress<double> progress,
        CancellationToken token)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Dispatcher
            .InvokeAsync(() =>
            {
                token.ThrowIfCancellationRequested();

                if (_active is not null) throw new InvalidOperationException("Sparkle 更新已在进行中");

                _active = this;
                _ready = ready;
                _progress = progress;

                try
                {
                    unsafe
                    {
                        if (_Begin(
                                request.Feed,
                                request.Archive,
                                request.Build,
                                request.Signature,
                                request.Bytes,
                                &_Notify)
                            == 0)
                            throw new InvalidOperationException("无法启动 Sparkle 更新");
                    }
                }
                catch
                {
                    _Reset();
                    throw;
                }
            })
            .ConfigureAwait(false);

        try
        {
            await ready
                .Task
                .WaitAsync(TimeSpan.FromMinutes(30), token)
                .ConfigureAwait(false);
        }
        catch
        {
            Cancel();
            throw;
        }
    }

    public Task<bool> InstallAsync(bool restart)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            if (_active != this
                || _stopping is not null
                || _ready?.Task.IsCompletedSuccessfully != true)
                return false;

            _Reset();

            return _Finish(restart ? 1 : 0) != 0;
        });
    }

    public void Cancel()
    {
        if (_active != this) return;

        Dispatcher.Invoke(() =>
        {
            if (_active != this || _stopping is not null) return;

            _stopping = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _ready?.TrySetCanceled();
            _ = _Finish(-1);
        });
    }

    private void _Reset()
    {
        _active = null;
        _stopping?.TrySetResult();
        _stopping = null;
        _progress = null;
        _ready = null;
    }

    [UnmanagedCallersOnly]
    private static void _Notify(int kind, double progress)
    {
        if (_active is not { _ready: { } ready } session) return;

        try
        {
            switch (kind)
            {
                case -2:
                    session._Reset();
                    break;
                case 0:
                    session._progress?.Report(progress);
                    break;
                case 1:
                    ready.TrySetResult();
                    break;
                default:
                    throw new InvalidDataException("Sparkle 更新未完成");
            }
        }
        catch (Exception ex)
        {
            session._Reset();
            ready.TrySetException(ex);
        }
    }

    [LibraryImport(
        Library,
        EntryPoint = "pcl_sparkle_begin",
        StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int _Begin(
        string feed,
        string archive,
        string build,
        string signature,
        long bytes,
        delegate* unmanaged<int, double, void> callback);

    [LibraryImport(Library, EntryPoint = "pcl_sparkle_build")]
    private static partial long _CurrentBuild();

    [LibraryImport(Library, EntryPoint = "pcl_sparkle_finish")]
    private static partial int _Finish(int action);
}