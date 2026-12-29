using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Watcher;

namespace PCL.Core.Minecraft.Launch;

/// <summary>一次启动的会话状态，所有状态变更通过该对象暴露。</summary>
public sealed class LaunchSession : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancellation;

    private readonly TaskCompletionSource<LaunchResult> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Lock _sync = new();
    private bool _completed;
    private bool _disposed;
    private double _progress;
    private LaunchStage _stage = LaunchStage.Preflight;
    private LaunchState _state = LaunchState.Running;

    internal LaunchSession(LaunchRequest request)
    {
        Request = request;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(request.CancellationToken);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public LaunchRequest Request { get; }

    public LaunchState State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    public LaunchStage Stage
    {
        get
        {
            lock (_sync)
            {
                return _stage;
            }
        }
    }

    public double Progress
    {
        get
        {
            lock (_sync)
            {
                return _progress;
            }
        }
    }

    public Process? Process { get; internal set; }
    public GameSession? Watcher { get; internal set; }
    public MinecraftInstance? Instance { get; internal set; }
    public JavaEntry? Java { get; internal set; }
    public string? MaxHeapArgument { get; internal set; }
    public LaunchCredential? Credential { get; internal set; }
    public Task<LaunchResult> Completion => _completion.Task;
    public CancellationToken CancellationToken => _cancellation.Token;
    public DateTime StartedAt { get; } = DateTime.UtcNow;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (State == LaunchState.Running)
            Cancel();

        try
        {
            Watcher?.Dispose();
        }
        catch
        {
            // 忽略释放异常。
        }

        Process?.Dispose();
        _cancellation.Dispose();
        await ValueTask.CompletedTask;
    }

    public event EventHandler<LaunchStateChangedEventArgs>? StateChanged;
    public event EventHandler<LaunchProgress>? ProgressChanged;
    public event EventHandler<LaunchLogEventArgs>? Log;

    public void Cancel()
    {
        if (!_cancellation.IsCancellationRequested)
            _cancellation.Cancel();
        try
        {
            Watcher?.Kill();
        }
        catch
        {
            // 会话可能已经结束。
        }

        try
        {
            if (Process is { HasExited: false } process)
                process.Kill(true);
        }
        catch
        {
            // 进程可能已经退出。
        }
    }

    internal void Report(LaunchStage stage, double progress, string? message = null)
    {
        LaunchStateChangedEventArgs? stateArgs = null;
        lock (_sync)
        {
            var oldState = _state;
            if (_completed
                || (stage is LaunchStage.DownloadingLibraries or LaunchStage.ResolvingJava
                    && (stage < _stage || progress < _progress)))
                return;
            _stage = stage;
            _progress = Math.Clamp(progress, 0d, 1d);
            _state = (oldState, stage) switch
            {
                (_, LaunchStage.Failed)
                    => LaunchState.Failed,

                (_, LaunchStage.Cancelled)
                    => LaunchState.Cancelled,

                (LaunchState.Running, LaunchStage.Completed)
                    => LaunchState.Completed,

                _ => oldState
            };

            if (oldState != _state)
                stateArgs = new LaunchStateChangedEventArgs(oldState, _state, stage);
        }

        var progressArgs = new LaunchProgress(stage, _progress, message);
        _Raise(ProgressChanged, progressArgs);
        if (stateArgs is not null)
            _Raise(StateChanged, stateArgs);
        if (!string.IsNullOrEmpty(message))
            _Raise(Log, new LaunchLogEventArgs(message));
    }

    public void WriteLog(string message)
    {
        _Raise(Log, new LaunchLogEventArgs(message));
    }

    internal bool Complete(LaunchResult result)
    {
        LaunchStateChangedEventArgs? stateArgs = null;
        lock (_sync)
        {
            if (_completed)
                return false;

            _completed = true;
            var oldState = _state;
            _state = result.Cancelled
                ? LaunchState.Cancelled
                : result.Success
                    ? LaunchState.Completed
                    : LaunchState.Failed;
            if (result.Success)
                _progress = 1d;
            if (oldState != _state)
                stateArgs = new LaunchStateChangedEventArgs(oldState, _state, _stage);
        }

        if (stateArgs is not null) _Raise(StateChanged, stateArgs);
        _completion.TrySetResult(result);
        return true;
    }

    internal void Fail(Exception error)
    {
        if (_completed) return;
        var result = new LaunchResult(
            false,
            error is OperationCanceledException,
            Watcher?.ExitCode,
            error,
            DateTime.UtcNow - StartedAt);
        Report(LaunchStage.Failed, Progress);
        Complete(result);
    }

    private void _Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null) return;
        foreach (var target in handler.GetInvocationList())
            try
            {
                ((EventHandler<T>)target)(this, args);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Launch", "启动会话事件处理器执行失败");
            }
    }
}