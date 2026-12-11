using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

/// <summary>执行一次完整启动。</summary>
public sealed class GameLauncher(
    ILaunchInteraction? interaction = null,
    ILaunchHook? hook = null,
    IJavaSelector? javaSelector = null,
    JavaRuntimeInstaller? javaInstaller = null,
    GameFileProvisioner? fileProvisioner = null,
    LaunchResourceProvisioner? resources = null,
    ILaunchCrashHandler? crashHandler = null)
{
    private readonly LaunchArgumentAssembler _argumentAssembler = new(resources);

    private readonly GameFileProvisioner _fileProvisioner =
        fileProvisioner ?? new GameFileProvisioner();

    private readonly ILaunchHook _hook = hook ?? new NullLaunchHook();
    private readonly ILaunchInteraction _interaction = interaction ?? new NullLaunchInteraction();

    private readonly JavaRuntimeInstaller _javaInstaller =
        javaInstaller ?? new JavaRuntimeInstaller();

    private readonly IJavaSelector _javaSelector = javaSelector ?? new JavaSelector();
    private readonly LaunchProcessStarter _processStarter = new();

    private readonly LaunchResourceProvisioner _resources =
        resources ?? new LaunchResourceProvisioner();

    private readonly LaunchWatcherService _watcherService = new(hook, crashHandler);

    public async Task RunAsync(LaunchSession session)
    {
        try
        {
            var request = session.Request;
            var settings = request.Settings;
            var instance = new MinecraftInstance(
                request.InstanceDirectory,
                request.GameDirectory,
                request.Isolation);
            session.Instance = instance;
            session.Report(LaunchStage.Preflight, 0.01d, "开始启动预检");
            var preflight = await new LaunchPreflight(_interaction)
                .CheckAsync(request, session.CancellationToken)
                .ConfigureAwait(false);
            if (!preflight.CanLaunch)
            {
                var message = string.Join("\n", preflight.Issues.Select(issue => issue.Message));
                throw new LaunchException(message);
            }

            var credential = await new CredentialResolver(_interaction)
                .ResolveAsync(instance, request, session.CancellationToken)
                .ConfigureAwait(false);
            session.Credential = credential;
            session.WriteLog($"使用档案：{credential.Name}（{credential.Type}）");

            session.Report(LaunchStage.ResolvingJava, 0.08d, "正在选择 Java");
            var java = await _ResolveJavaAsync(instance, request, session, settings)
                .ConfigureAwait(false);
            session.Java = java;

            session.Report(LaunchStage.PlanningFiles, 0.15d, "正在检查游戏文件");
            var filePlan = new GameFilePlanner(instance).Create();
            if (!request.Overrides.SkipFileProvisioning)
            {
                session.Report(LaunchStage.DownloadingLibraries, 0.18d, "正在补全游戏文件");
                var provision = await _fileProvisioner
                    .ProvisionAsync(
                        instance,
                        filePlan,
                        credential,
                        settings,
                        new Progress<double>(value => session.Report(
                            LaunchStage.DownloadingLibraries,
                            0.18d + value * 0.35d)),
                        session.CancellationToken)
                    .ConfigureAwait(false);

                if (provision.Failed > 0)
                    throw new LaunchException(
                        $"游戏文件补全失败：\n{string.Join("\n", provision.Errors.Take(10))}");
            }

            session.Report(LaunchStage.ExtractingNatives, 0.55d, "正在解压 Natives");
            NativesExtractor.Extract(instance, filePlan.Libraries, session.WriteLog);

            session.Report(LaunchStage.PreparingEnvironment, 0.60d, "正在准备启动环境");
            GameOptionsFile.Apply(instance, settings);
            LauncherProfilesFile.MergeMicrosoftProfile(instance.GameDirectory, credential);
            _ApplyGpuPreference(java, settings);

            session.Report(LaunchStage.BuildingArguments, 0.65d, "正在生成启动参数");
            var (_, _, allArguments, replacements) =
                _argumentAssembler.Build(
                    instance,
                    credential,
                    request,
                    filePlan,
                    java,
                    settings);

            session.Report(LaunchStage.RunningPreLaunch, 0.70d, "正在执行预启动命令");
            await _RunPreLaunchCommandsAsync(
                    instance,
                    replacements,
                    session,
                    settings,
                    session.CancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrEmpty(request.ExportScriptPath))
            {
                session.Report(LaunchStage.PreparingEnvironment, 0.72d, "正在导出启动脚本");
                var globalCommand = new ArgumentSubstitutor(replacements)
                    .Replace(settings.GlobalPreLaunchCommand);
                var instanceCommand = new ArgumentSubstitutor(replacements)
                    .Replace(settings.InstancePreLaunchCommand);
                new LaunchScriptExporter().Export(
                    instance,
                    java,
                    allArguments,
                    globalCommand,
                    instanceCommand,
                    request.ExportScriptPath,
                    credential);
                session.Report(
                    LaunchStage.Completed,
                    1d,
                    "启动脚本导出完成");
                session.Complete(
                    new LaunchResult(
                        true,
                        false,
                        null,
                        null,
                        DateTime.UtcNow - session.StartedAt));
                return;
            }

            _TryExportLatestScript(
                instance,
                java,
                allArguments,
                replacements,
                settings,
                credential);

            session.Report(LaunchStage.StartingProcess, 0.75d, "正在启动游戏进程");
            var process = LaunchProcessStarter.Start(
                instance,
                java,
                allArguments,
                request,
                settings);
            session.Process = process;
            try
            {
                await _hook
                    .OnProcessStartedAsync(session, session.CancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Launch", "进程启动 hook 执行失败");
            }

            session.WriteLog($"游戏进程已启动：{process.Id}");

            session.Report(LaunchStage.WaitingForWindow, 0.80d, "正在等待游戏窗口");
            var watcher = _watcherService.Start(
                session,
                instance,
                process,
                request,
                java,
                settings);
            session.Watcher = watcher;
            await LaunchWatcherService.WaitAsync(session, watcher).ConfigureAwait(false);

            var result = new LaunchResult(
                true,
                false,
                process.HasExited ? process.ExitCode : null,
                null,
                DateTime.UtcNow - session.StartedAt);
            session.Report(LaunchStage.Completed, 1d, "Minecraft 启动完成");
            try
            {
                await _hook
                    .OnCompletedAsync(session, result, session.CancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Launch", "启动完成 hook 执行失败");
            }

            session.Complete(result);
        }
        catch (OperationCanceledException)
        {
            session.Report(
                LaunchStage.Cancelled,
                session.Progress,
                "启动已取消");
            session.Complete(
                new LaunchResult(
                    false,
                    true,
                    null,
                    null,
                    DateTime.UtcNow - session.StartedAt));
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Launch", "Minecraft 启动失败");
            session.WriteLog($"启动失败：{ex}");
            session.Fail(ex);
        }
    }

    private async Task<JavaEntry> _ResolveJavaAsync(
        MinecraftInstance instance,
        LaunchRequest request,
        LaunchSession session,
        ILaunchSettings settings)
    {
        if (request.Java is not null)
            return request.Java;

        var requirement = JavaRequirementResolver.Resolve(instance);
        var java = await _javaSelector
            .SelectAsync(
                instance,
                requirement,
                settings,
                cancellationToken: session.CancellationToken)
            .ConfigureAwait(false);
        if (java is not null)
            return java;

        var code = JavaSelector.GetDownloadCode(requirement);
        if (!await _interaction
                .ConfirmJavaDownloadAsync(code, session.CancellationToken)
                .ConfigureAwait(false))
            throw new LaunchException($"没有可用的 Java {code}");

        session.Report(LaunchStage.ResolvingJava, 0.10d, $"正在下载 Java {code}");
        await _javaInstaller
            .InstallAsync(
                requirement.RecommendedComponent ?? code,
                new Progress<double>(value => session.Report(
                    LaunchStage.ResolvingJava,
                    0.10d + value * 0.04d)),
                session.CancellationToken)
            .ConfigureAwait(false);

        await _javaSelector.RefreshAsync().ConfigureAwait(false);
        java = await _javaSelector
            .SelectAsync(
                instance,
                requirement,
                settings,
                cancellationToken: session.CancellationToken)
            .ConfigureAwait(false);
        return java ?? throw new LaunchException($"Java {code} 安装后仍不可用");
    }

    private static void _ApplyGpuPreference(JavaEntry java, ILaunchSettings settings)
    {
        if (!settings.SetGpuPreference)
            return;

        var service = ApplicationRuntime.GetService<IGpuPreferenceService>();
        if (service is not { IsSupported: true })
            return;

        try
        {
            service.Set(java.Installation.JavaExePath, true);
        }
        catch (Exception ex)
        {
            var elevation = ApplicationRuntime.GetService<IElevationService>();
            if (elevation is null || elevation.IsElevated)
            {
                LogWrapper.Warn(ex, "Launch", "设置 GPU 偏好失败");
                return;
            }

            try
            {
                using var process = elevation.StartElevated(
                    Basics.ExecutablePath,
                    $"--gpu \"{java.Installation.JavaExePath}\" 1");
                if (process is null || !process.WaitForExit(30_000))
                {
                    process?.Kill(true);
                    throw new TimeoutException("提权设置 GPU 偏好超时");
                }
            }
            catch (Exception inner)
            {
                LogWrapper.Warn(inner, "Launch", "提权设置 GPU 偏好失败");
            }
        }
    }

    private static async Task _RunPreLaunchCommandsAsync(
        MinecraftInstance instance,
        IReadOnlyDictionary<string, string> replacements,
        LaunchSession session,
        ILaunchSettings settings,
        CancellationToken cancellationToken)
    {
        var shell = ApplicationRuntime.GetService<IShellCommandService>();
        if (shell is null)
            return;

        var commands = new[]
        {
            (Command: settings.GlobalPreLaunchCommand,
                Wait: settings.GlobalPreLaunchCommandWait),
            (Command: settings.InstancePreLaunchCommand,
                Wait: settings.InstancePreLaunchCommandWait)
        };
        foreach (var (raw, wait) in commands)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            var command = new ArgumentSubstitutor(replacements).Replace(raw);
            if (string.IsNullOrWhiteSpace(command))
                continue;

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var process = new Process();
                process.StartInfo = shell.CreateCommand(command, instance.GameDirectory);
                process.Start();
                if (!wait)
                    continue;

                try
                {
                    await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try
                    {
                        if (!process.HasExited) process.Kill(true);
                    }
                    catch
                    {
                        // 进程可能已经退出。
                    }

                    throw;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Launch", $"执行预启动命令失败：{command}");
            }
        }
    }

    private static void _TryExportLatestScript(
        MinecraftInstance instance,
        JavaEntry java,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> replacements,
        ILaunchSettings settings,
        LaunchCredential credential)
    {
        try
        {
            new LaunchScriptExporter().Export(
                instance,
                java,
                arguments,
                new ArgumentSubstitutor(replacements).Replace(settings.GlobalPreLaunchCommand),
                new ArgumentSubstitutor(replacements).Replace(settings.InstancePreLaunchCommand),
                null,
                credential);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Launch", "导出最新启动脚本失败");
        }
    }
}