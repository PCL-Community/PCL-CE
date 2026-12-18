using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Watcher;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

/// <summary>创建并启动游戏进程。</summary>
public sealed class LaunchProcessStarter
{
    public static Process Start(
        MinecraftInstance instance,
        JavaEntry java,
        IReadOnlyList<string> arguments,
        LaunchRequest request,
        ILaunchSettings settings)
    {
        var noJavaw = request.Overrides.NoJavaw
            ?? settings.NoJavaw;
        var fileName = noJavaw
            ? java.Installation.JavaExePath
            : java.Installation.JavawExePath ?? java.Installation.JavaExePath;

        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = ClassPathBuilder.Shorten(instance.WorkingDirectory),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = noJavaw
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        startInfo.EnvironmentVariables["appdata"] = ClassPathBuilder.Shorten(instance.GameDirectory);

        ApplicationRuntime
            .GetService<IProcessEnvironmentService>()
            ?.PrependPathVariable(startInfo, ClassPathBuilder.Shorten(java.Installation.JavaFolder));

        var launchEnvironment = ApplicationRuntime.GetService<ILaunchEnvironmentService>();
        if (launchEnvironment is { IsSupported: true })
        {
            launchEnvironment.ApplyGpuPreference(
                startInfo,
                settings.SetGpuPreference,
                message =>
                    LogWrapper.Info("Launch", message));
            if (GameRendererSelection.Capabilities.RendererBackend
                == RendererBackend.MesaEnvironment)
                launchEnvironment.ApplyRenderer(
                    startInfo,
                    GameRendererSelection.Resolve(settings),
                    message => LogWrapper.Info("Launch", message));
        }

        var process = new Process
        {
            StartInfo = startInfo
        };
        process.Start();
        _ApplyPriority(process, settings);
        return process;
    }

    private static void _ApplyPriority(Process process, ILaunchSettings settings)
    {
        try
        {
            process.PriorityBoostEnabled = true;
            process.PriorityClass = settings.ProcessPriority switch
            {
                GameProcessPriority.RealTime => ProcessPriorityClass.RealTime,
                GameProcessPriority.High => ProcessPriorityClass.High,
                GameProcessPriority.AboveNormal => ProcessPriorityClass.AboveNormal,
                GameProcessPriority.BelowNormal => ProcessPriorityClass.BelowNormal,
                _ => process.PriorityClass
            };
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "设置游戏进程优先级失败");
        }
    }
}

/// <summary>创建游戏窗口/日志监视器，并把窗口 ready 转成启动钩子。</summary>
public sealed class LaunchWatcherService(
    ILaunchHook? hook = null,
    ILaunchCrashHandler? crashHandler = null)
{
    private readonly ILaunchCrashHandler _crashHandler =
        crashHandler ?? new NullLaunchCrashHandler();

    private readonly ILaunchHook _hook = hook ?? new NullLaunchHook();

    public GameSession Start(
        LaunchSession session,
        MinecraftInstance instance,
        Process process,
        LaunchRequest request,
        JavaEntry java,
        ILaunchSettings settings)
    {
        var title = request.Overrides.WindowTitle;
        if (string.IsNullOrEmpty(title)) title = settings.Title;

        var jstack = Path.Combine(
            java.Installation.JavaFolder,
            ApplicationRuntime.Current.Platform.Java.JstackExecutableName);
        var watcher = GameWatcherService.StartSession(
            process,
            new GameSessionOptions
            {
                Metadata = new GameSessionMetadata(
                    instance.Name,
                    instance.Info.ToString(),
                    instance.ReleaseTime,
                    instance.Directory,
                    instance.WorkingDirectory),
                WindowTitleTemplate = title,
                CaptureLiveLog = request.CaptureLiveLog,
                StackDumpToolPath = File.Exists(jstack) ? jstack : null,
                MaximizeWindow = settings.GameWindowMode == GameWindowSizeMode.Maximized,
                ReportProgress = value => session.Report(
                    LaunchStage.WaitingForWindow,
                    0.80d + value * 0.18d),
                AbortToken = session.CancellationToken
            },
            args =>
            {
                session.WriteLog("检测到游戏崩溃");
                _crashHandler.Handle(session, instance, args);
            });
        var readyHookStarted = 0;

        watcher.StateChanged += (_, args) =>
        {
            if (args.NewState == GameSessionState.Running)
                OnWatcherRunning();
        };

        if (watcher.State == GameSessionState.Running)
            OnWatcherRunning();
        return watcher;

        void OnWatcherRunning()
        {
            if (Interlocked.Exchange(ref readyHookStarted, 1) != 0)
                return;
            _ = _InvokeWindowReadyHookAsync(session);
        }
    }

    public static async Task WaitAsync(LaunchSession session, GameSession watcher)
    {
        var token = session.CancellationToken;
        while (watcher is { State: GameSessionState.Loading } && !token.IsCancellationRequested)
            await Task.Delay(100, token).ConfigureAwait(false);

        token.ThrowIfCancellationRequested();
        switch (watcher.State)
        {
            case GameSessionState.Crashed:
                await watcher.WaitForCrashOutputAsync().ConfigureAwait(false);
                throw new LaunchException("Minecraft 启动失败或崩溃");
            case GameSessionState.Canceled:
                throw new OperationCanceledException(token);
        }
    }

    private async Task _InvokeWindowReadyHookAsync(LaunchSession session)
    {
        try
        {
            await _hook
                .OnWindowReadyAsync(session, session.CancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "窗口 ready hook 执行失败");
        }
    }
}