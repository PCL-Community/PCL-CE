using Microsoft.VisualBasic.CompilerServices;
using PCL.Core.App.Localization;
using PCL.Core.Utils;

namespace PCL;

public static partial class Loading
{
    public abstract class LoaderTask : LoaderBase
    {
        /// <summary>
        ///     上次完成加载时的时间。
        /// </summary>
        public long lastFinishedTime;

        /// <summary>
        ///     最后一次运行加载器的线程。可能为 Nothing，或线程已结束。
        /// </summary>
        public Task? lastRunningTask;

        /// <summary>
        ///     在输入相同时使用原有结果的超时，单位为毫秒。
        /// </summary>
        public int reloadTimeout = -1;

        /// <summary>
        ///     当前执行线程是否应当中断。只应用在加载器的工作线程中判断，不可跨线程调用。
        /// </summary>
        public bool IsAborted => IsAbortedWithThread(Task.CurrentId ?? -1);

        /// <summary>
        ///     当前执行线程是否应当中断。需要手动提供加载器线程，用于需要跨线程检查的情况。
        /// </summary>
        public bool IsAbortedWithThread(int compareTaskId)
        {
            var running = Volatile.Read(ref lastRunningTask);
            return running is null
                || compareTaskId != running.Id
                || State == LoadState.Aborted;
        }

        public abstract bool ShouldStart(
            ref object? input,
            bool isForceRestart = false,
            bool ignoreReloadTimeout = false);

        public abstract object? StartGetInputNoType(
            object? input = null,
            Func<object>? inputDelegate = null);
    }

    public abstract class LoaderTask<InputType> : LoaderTask
    {
        private CancellationTokenSource? _cancelToken;

        public InputType? input;
        protected internal Func<InputType?>? inputDelegate;

        private protected abstract void RunLoader();
        private protected Func<InputType?, CancellationToken, Task>? asyncLoader;

        public CancellationToken AbortedToken =>
            _cancelToken?.Token
            ?? new CancellationToken(true);

        public InputType? StartGetInput(
            InputType? input = default,
            Func<InputType?>? inputDelegate = null)
        {
            inputDelegate ??= this.inputDelegate;
            if (inputDelegate is null) return input;
            // 该逻辑未考虑值类型恰好传入 default 值（如 double 传了 0.0）的情况，可能产生未定义行为
            if (EqualityComparer<InputType>.Default.Equals(input, default))
                LauncherCommon.RunInUiWait(() => input = inputDelegate());
            return input;
        }

        public override object? StartGetInputNoType(
            object? input = null,
            Func<object?>? inputDelegate = null)
        {
            return StartGetInput(
                input is null
                    ? default
                    : (InputType?)input,
                inputDelegate is null
                    ? null
                    : () => (InputType?)inputDelegate());
        }

        public override bool ShouldStart(
            ref object? input,
            bool isForceRestart = false,
            bool ignoreReloadTimeout = false)
        {
            ResolveInput(ref input);
            lock (lockState)
            {
                return ShouldStartWithInput(input, isForceRestart, ignoreReloadTimeout);
            }
        }

        private void ResolveInput(ref object? input)
        {
            try
            {
                input = StartGetInput(Conversions.ToGenericParameter<InputType>(input));
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    $"加载输入获取失败（{name}）",
                    LauncherLogLevel.Hint,
                    userSummary: Lang.Text("Application.Loader.Error.OperationFailed"));
                Error = ex;
                lock (lockState)
                {
                    State = LoadState.Failed;
                }
            }
        }

        private bool ShouldStartWithInput(
            object? input,
            bool isForceRestart,
            bool ignoreReloadTimeout)
        {
            if (isForceRestart)
                return true;

            if (input is null != this.input is null)
                return true;

            if (input is not null && !input.Equals(this.input))
                return true;

            var state = State;
            if (state == LoadState.Loading)
                return false;
            if (state != LoadState.Finished)
                return true;

            return !ignoreReloadTimeout
                && reloadTimeout != -1
                && lastFinishedTime != 0L
                && TimeUtils.GetTimeTick() - lastFinishedTime >= reloadTimeout;
        }

        public override void Start(object? input = null, bool isForceRestart = false)
        {
            ResolveInput(ref input);
            Task? running;
            CancellationTokenSource? previous;
            CancellationTokenSource current;
            lock (lockState)
            {
                if (!ShouldStartWithInput(input, isForceRestart, false)) return;
                this.input = Conversions.ToGenericParameter<InputType>(input);
                running = lastRunningTask;
                previous = State == LoadState.Loading ? _cancelToken : null;
                current = _cancelToken = new CancellationTokenSource();
                Volatile.Write(ref lastRunningTask, null);
                isForceRestarting = isForceRestart;
                State = LoadState.Loading;
                if (current == _cancelToken) Progress = -1;
                if (previous is null)
                {
                    StartCurrent(current);
                    return;
                }
            }

            try
            {
                CancelPrevious(running, previous);
            }
            finally
            {
                lock (lockState)
                {
                    StartCurrent(current);
                }
            }
        }

        private void StartCurrent(CancellationTokenSource current)
        {
            if (_cancelToken != current || State != LoadState.Loading) return;
            if (asyncLoader is not null)
            {
                Volatile.Write(ref lastRunningTask, StartAsync(input, current.Token));
                return;
            }

            var task = CreateWorker();
            Volatile.Write(ref lastRunningTask, task);
            task.Start(TaskScheduler.Default);
        }

        private Task CreateWorker()
        {
            // 因 IsAborted 提前中止说明已有新线程重启，此时不应改为 Aborted；手动取消才改为 Aborted
            return new Task(
                () =>
                {
                    try
                    {
                        if (IsAborted) return;
                        if (LauncherCommon.ModeDebug)
                            LauncherCommon.Log(
                                $"[Loader] 加载线程 {name} ({Task.CurrentId}) 已{(isForceRestarting ? "强制" : "")}启动");
                        RunLoader();
                        if (IsAborted)
                        {
                            LauncherCommon.Log(
                                $"[Loader] 加载线程 {name} ({Task.CurrentId}) 已中断但线程正常运行至结束，输出被弃用（最新线程：{lastRunningTask?.Id ?? -1}）",
                                LauncherLogLevel.Developer);
                            return;
                        }

                        if (LauncherCommon.ModeDebug)
                            LauncherCommon.Log($"[Loader] 加载线程 {name} ({Task.CurrentId}) 已完成");
                        RaisePreviewFinish();
                        lock (lockState)
                        {
                            if (IsAborted) return;
                            lastFinishedTime = TimeUtils.GetTimeTick();
                            State = LoadState.Finished;
                        }
                    }
                    catch (CancelledException ex)
                    {
                        if (LauncherCommon.ModeDebug)
                            LauncherCommon.Log(
                                ex,
                                $"加载线程 {name} ({Task.CurrentId}) 已触发取消中断，已完成 {Math.Round(Progress * 100d)}%");
                        lock (lockState)
                        {
                            if (!IsAborted) State = LoadState.Aborted;
                        }
                    }
                    catch (ThreadInterruptedException ex)
                    {
                        if (LauncherCommon.ModeDebug)
                            LauncherCommon.Log(
                                ex,
                                $"加载线程 {name} ({Task.CurrentId}) 已触发线程中断，已完成 {Math.Round(Progress * 100d)}%");
                        lock (lockState)
                        {
                            if (!IsAborted) State = LoadState.Aborted;
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (lockState)
                        {
                            if (!IsAborted) Fail(ex);
                        }
                    }
                },
                TaskCreationOptions.DenyChildAttach);
        }

        private Task StartAsync(InputType? value, CancellationToken token)
        {
            return Task.Run(() => asyncLoader!(value, token));
        }

        private protected void Fail(Exception ex)
        {
            if (_IsAlreadyNotified(ex))
                LauncherCommon.Log(
                    $"[Loader] 加载线程 {name} ({Task.CurrentId}) 的失败已提示用户，不重复记录",
                    LauncherLogLevel.Developer);
            else
                LauncherCommon.Log(
                    ex,
                    $"加载线程 {name} ({Task.CurrentId}) 出错，已完成 {Math.Round(Progress * 100d)}%",
                    LauncherLogLevel.Developer);
            Error = ex;
            State = LoadState.Failed;
        }

        public override void Abort()
        {
            Task? running;
            CancellationTokenSource? previous;
            lock (lockState)
            {
                if (State != LoadState.Loading) return;
                running = lastRunningTask;
                previous = _cancelToken;
                Volatile.Write(ref lastRunningTask, null);
                _cancelToken = null;
                State = LoadState.Aborted;
            }

            CancelPrevious(running, previous);
        }

        private void CancelPrevious(Task? running, CancellationTokenSource? cancellation)
        {
            if (running is not null && LauncherCommon.ModeDebug)
                LauncherCommon.Log($"[Loader] 加载线程 {name} ({running.Id}) 已中断");
            cancellation?.Cancel();
        }

        /// <summary>复合加载器会用普通异常包装子加载器的错误，因此需要检查整个内部异常链。</summary>
        private static bool _IsAlreadyNotified(Exception exception) =>
            exception is UserAlreadyNotifiedException
            || (exception.InnerException is not null && _IsAlreadyNotified(exception.InnerException));
    }

    /// <summary>用于异步执行并监控单一函数的加载器。</summary>
    public class LoaderTask<InputType, OutputType> : LoaderTask<InputType>
    {
        protected internal Action<LoaderTask<InputType, OutputType>>? loadDelegate;
        public OutputType? output;

        protected internal ThreadPriority threadPriority;

        public LoaderTask(
            string name,
            Action<LoaderTask<InputType, OutputType>> loadDelegate,
            InputType? input = default,
            Func<InputType?>? inputDelegate = null,
            ThreadPriority priority = ThreadPriority.Normal)
        {
            this.name = name;
            this.loadDelegate = loadDelegate;
            this.input = input;
            this.inputDelegate = inputDelegate;
        }

        private LoaderTask(string name, Func<InputType?, CancellationToken, Task<OutputType>> load)
        {
            this.name = name;
            asyncLoader = async (value, token) =>
            {
                bool Current()
                {
                    return State == LoadState.Loading && token == AbortedToken;
                }

                try
                {
                    token.ThrowIfCancellationRequested();
                    var result = await load(value, token).ConfigureAwait(false);
                    lock (lockState)
                    {
                        if (!Current()) return;
                        output = result;
                        RaisePreviewFinish();
                        if (!Current()) return;
                        lastFinishedTime = TimeUtils.GetTimeTick();
                        State = LoadState.Finished;
                    }
                }
                catch (Exception ex)
                {
                    lock (lockState)
                    {
                        if (!Current()) return;
                        if (ex is CancelledException or ThreadInterruptedException
                            || (ex is OperationCanceledException && token.IsCancellationRequested))
                            State = LoadState.Aborted;
                        else
                            Fail(ex);
                    }
                }
            };
        }

        internal static LoaderTask<InputType, OutputType> CreateAsync(
            string name,
            Func<InputType?, CancellationToken, Task<OutputType>> load)
        {
            return new LoaderTask<InputType, OutputType>(name, load);
        }

        private protected override void RunLoader()
        {
            loadDelegate!(this);
        }
    }
}