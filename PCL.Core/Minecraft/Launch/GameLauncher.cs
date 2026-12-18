using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Platform;
using PCL.Core.Utils.Secret;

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
        var token = session.CancellationToken;

        try
        {
            var request = session.Request;
            var settings = request.Settings;
            var instance = session.Instance = new MinecraftInstance(
                request.InstanceDirectory,
                request.GameDirectory,
                request.Isolation);

            session.Report(LaunchStage.Preflight, 0.01d, "开始启动预检");
            var preflight = await new LaunchPreflight(_interaction)
                .CheckAsync(request, token)
                .ConfigureAwait(false);
            if (!preflight.CanLaunch)
                throw new LaunchException(
                    string.Join('\n', preflight.Issues.Select(static issue => issue.Message)));

            var credential = session.Credential = await new CredentialResolver(_interaction)
                .ResolveAsync(instance, request, token)
                .ConfigureAwait(false);
            session.WriteLog($"使用档案：{credential.Name}（{credential.Type}）");

            session.Report(LaunchStage.ResolvingJava, 0.08d, "正在选择 Java");
            var java = session.Java = await _ResolveJavaAsync(instance, request, session, settings)
                .ConfigureAwait(false);

            session.Report(LaunchStage.PlanningFiles, 0.15d, "正在检查游戏文件");
            var skip = request.Overrides.SkipFileProvisioning;
            var filePlan = new GameFilePlanner(instance).Create(skip);
            if (!skip)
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
                        token)
                    .ConfigureAwait(false);

                if (provision is { Failed: > 0 })
                    throw new LaunchException(
                        $"游戏文件补全失败：\n{string.Join('\n', provision.Errors.Take(10))}");
            }

            session.Report(LaunchStage.ExtractingNatives, 0.55d, "正在解压 Natives");
            token.ThrowIfCancellationRequested();
            NativesExtractor.Extract(instance, filePlan.Libraries, session.WriteLog);

            session.Report(LaunchStage.PreparingEnvironment, 0.60d, "正在准备启动环境");
            token.ThrowIfCancellationRequested();
            GameOptionsFile.Apply(instance, settings);
            LauncherProfilesFile.MergeMicrosoftProfile(instance.GameDirectory, credential);
            _ApplyGpuPreference(java, settings);

            session.Report(LaunchStage.BuildingArguments, 0.65d, "正在生成启动参数");
            var (jvmArguments, _, allArguments, replacements) = _argumentAssembler.Build(
                instance,
                credential,
                request,
                filePlan,
                java,
                settings);

            session.MaxHeapArgument = allArguments
                .Take(jvmArguments.Count)
                .LastOrDefault(argument => argument.StartsWith("-Xmx", StringComparison.Ordinal));
            var title = request.Overrides.WindowTitle ?? settings.Title;
            var now = DateTime.Now;
            var templates = BuildTemplates(
                instance,
                credential,
                java,
                settings,
                title,
                replacements,
                now);
            var template = new ArgumentSubstitutor(templates);
            title = template.Replace(title);

            if (request.ExportScriptPath is { Length: > 0 } exportPath)
            {
                session.Report(LaunchStage.PreparingEnvironment, 0.72d, "正在导出启动脚本");
                var globalCommand = template.Replace(settings.GlobalPreLaunchCommand);
                var instanceCommand = template.Replace(settings.InstancePreLaunchCommand);
                token.ThrowIfCancellationRequested();

                new LaunchScriptExporter().Export(
                    instance,
                    java,
                    allArguments,
                    globalCommand,
                    instanceCommand,
                    exportPath,
                    credential);

                session.Report(LaunchStage.Completed, 1d, "启动脚本导出完成");
                session.Complete(
                    new LaunchResult(
                        true,
                        false,
                        null,
                        null,
                        DateTime.UtcNow - session.StartedAt));
                return;
            }

            session.Report(LaunchStage.RunningPreLaunch, 0.70d, "正在执行预启动命令");
            await _RunPreLaunchCommandsAsync(instance, templates, session, settings, token)
                .ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            _TryExportLatestScript(instance, java, allArguments, templates, settings, credential);

            session.Report(LaunchStage.StartingProcess, 0.75d, "正在启动游戏进程");
            token.ThrowIfCancellationRequested();
            var process = session.Process = LaunchProcessStarter.Start(
                instance,
                java,
                allArguments,
                request,
                settings);

            if (token.IsCancellationRequested)
            {
                session.Cancel();
                token.ThrowIfCancellationRequested();
            }

            await InvokeHookSafelyAsync(
                    () => _hook.OnProcessStartedAsync(session, token),
                    "进程启动 hook 执行失败")
                .ConfigureAwait(false);

            session.WriteLog($"游戏进程已启动：{process.Id}");

            session.Report(LaunchStage.WaitingForWindow, 0.80d, "正在等待游戏窗口");
            var watcher = session.Watcher = _watcherService.Start(
                session,
                instance,
                process,
                request with
                {
                    Overrides = request.Overrides with
                    {
                        WindowTitle = title
                    }
                },
                java,
                settings);
            await LaunchWatcherService.WaitAsync(session, watcher).ConfigureAwait(false);

            var result = new LaunchResult(
                true,
                false,
                process.HasExited ? process.ExitCode : null,
                null,
                DateTime.UtcNow - session.StartedAt);
            session.Report(LaunchStage.Completed, 1d, "Minecraft 启动完成");

            await InvokeHookSafelyAsync(
                    () => _hook.OnCompletedAsync(session, result, token),
                    "启动完成 hook 执行失败")
                .ConfigureAwait(false);

            session.Complete(result);
        }
        catch (OperationCanceledException)
        {
            session.Report(LaunchStage.Cancelled, session.Progress, "启动已取消");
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
            LogWrapper.Debug(ex, "Launch", "Minecraft 启动失败");
            session.WriteLog($"启动失败：{ex}");
            session.Fail(ex);
        }

        return;

        static Dictionary<string, string> BuildTemplates(
            MinecraftInstance instance,
            LaunchCredential credential,
            JavaEntry java,
            ILaunchSettings settings,
            string title,
            IReadOnlyDictionary<string, string> replacements,
            DateTime now)
        {
            var templates = new Dictionary<string, string>(19 + replacements.Count)
            {
                ["{pcl_version}"] = settings.LauncherVersion,
                ["{pcl_version_code}"] = Basics.VersionCode.ToString(),
                ["{pcl_version_branch}"] = settings.LauncherBranch,
                ["{path}"] = Basics.CurrentDirectory,
                ["{path_with_name}"] = Basics.ExecutablePath,
                ["{path_temp}"] = MinecraftInstancePaths.EnsureTrailingSeparator(Paths.Temp),
                ["{java}"] = java.Installation.JavaFolder,
                ["{minecraft}"] = instance.GameDirectory,
                ["{version_path}"] = instance.Directory,
                ["{verpath}"] = instance.Directory,
                ["{version_indie}"] = instance.WorkingDirectory,
                ["{verindie}"] = instance.WorkingDirectory,
                ["{name}"] = instance.Name,
                ["{version}"] = instance.Info.VanillaName is "Unknown" or "Old" or "pending"
                    ? instance.Name
                    : instance.Info.VanillaName,
                ["{user}"] = credential.Name,
                ["{uuid}"] = credential.Uuid.ToLowerInvariant(),
                ["{login}"] = credential.Type switch
                {
                    "Legacy" => "离线",
                    "Microsoft" => "正版",
                    _ => "Authlib-Injector"
                },
                ["{date}"] = Lang.Date(now, "d"),
                ["{time}"] = Lang.Date(now, "T")
            };

            if (title.Contains("{identify}")
                || settings.GlobalPreLaunchCommand.Contains("{identify}")
                || settings.InstancePreLaunchCommand.Contains("{identify}"))
                templates["{identify}"] = Identify.LauncherId;

            foreach (var (key, value) in replacements)
                templates.Add(key, value);

            return templates;
        }

        static async ValueTask InvokeHookSafelyAsync(Func<ValueTask> action, string warningMessage)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Launch", warningMessage);
            }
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

        var code = JavaSelector.GetDownloadCode(requirement)
            ?? throw new LaunchException("该实例需要手动安装兼容的 Java 运行时");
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
        var service = ApplicationRuntime.GetService<IGpuPreferenceService>();
        if (service is not { IsSupported: true })
            return;

        ApplyGpuPreference(java.Installation.JavaExePath, settings.SetGpuPreference, service);
    }

    internal static void ApplyGpuPreference(
        string javaExePath,
        bool enabled,
        IGpuPreferenceService service)
    {
        try
        {
            service.Set(javaExePath, enabled);
        }
        catch (Exception ex)
        {
            var elevation = ApplicationRuntime.GetService<IElevationService>();
            if (elevation is null || elevation.IsElevated || !enabled)
            {
                LogWrapper.Warn(ex, "Launch", "设置 GPU 偏好失败");
                return;
            }

            try
            {
                using var process = elevation.StartElevated(
                    Basics.ExecutablePath,
                    $"--gpu \"{javaExePath}\" 1");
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