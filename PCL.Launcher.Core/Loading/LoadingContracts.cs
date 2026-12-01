namespace PCL;

/// <summary>加载器业务状态。</summary>
public enum LoadState
{
    Waiting,
    Loading,
    Finished,
    Failed,
    Aborted
}

/// <summary>加载动画的显示状态。</summary>
public enum LoadingState
{
    Unloaded,
    Stop,
    Run,
    Error
}

/// <summary>
///     指示用户手动取消了操作，或用户已知晓操作被取消的原因。
///     此类异常不应再作为错误提示或写入错误日志，因此不携带面向用户的消息。
/// </summary>
public class CancelledException : Exception
{
    public CancelledException() : base(string.Empty)
    {
    }

    public CancelledException(Exception? innerException) : base(string.Empty, innerException)
    {
    }
}

/// <summary>
///     指示失败原因已经通过弹窗或提示告知用户，调用方不应再次提示或记录该异常。
///     与 <see cref="CancelledException" /> 不同，它表示操作已经失败，而不是用户主动取消。
/// </summary>
public class UserAlreadyNotifiedException : Exception
{
    public UserAlreadyNotifiedException() : base(string.Empty)
    {
    }

    public UserAlreadyNotifiedException(Exception? innerException)
        : base(string.Empty, innerException)
    {
    }
}

/// <summary>加载动画触发源。</summary>
public interface ILoadingTrigger
{
    delegate void LoadingStateChangedEventHandler(LoadingState newState, LoadingState oldState);

    delegate void ProgressChangedEventHandler(double newProgress, double oldProgress);

    bool IsLoader { get; }
    double Progress { get; }
    Exception? Error { get; }
    LoadingState LoadingState { get; set; }
    event LoadingStateChangedEventHandler? LoadingStateChanged;
    event ProgressChangedEventHandler? ProgressChanged;
}

/// <summary>不依赖 UI 的加载状态模拟器，用于没有真实加载器时驱动动画。</summary>
public class MyLoadingStateSimulator : ILoadingTrigger
{
    private LoadingState _LoadingState { get; set; } = LoadingState.Unloaded;

    public LoadingState LoadingState
    {
        get => _LoadingState;
        set
        {
            if (_LoadingState == value)
                return;
            var oldState = _LoadingState;
            _LoadingState = value;
            LoadingStateChanged?.Invoke(value, oldState);
        }
    }

    public bool IsLoader { get; } = false;

    public double Progress => 0;
    public Exception? Error => null;

    public event ILoadingTrigger.LoadingStateChangedEventHandler? LoadingStateChanged;
    public event ILoadingTrigger.ProgressChangedEventHandler? ProgressChanged;
}