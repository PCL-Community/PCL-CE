using System;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

public interface IGameLaunchService
{
    LaunchSession? Current { get; }
    bool IsLaunching { get; }

    Task<LaunchPreflightResult> PreflightAsync(
        LaunchRequest request,
        CancellationToken cancellationToken = default);

    Task<LaunchSession?> StartAsync(LaunchRequest request);
}

/// <summary>启动服务入口，每次启动创建独立会话。</summary>
public sealed class GameLaunchService(
    ILaunchInteraction interaction,
    ILaunchHook hook,
    ILaunchGate? gate = null,
    ILaunchCrashHandler? crashHandler = null)
    : IGameLaunchService
{
    private static readonly Lazy<IGameLaunchService> _Fallback = new(() =>
        new GameLaunchService(new NullLaunchInteraction(), new NullLaunchHook()));

    private readonly ILaunchCrashHandler _crashHandler =
        crashHandler ?? new NullLaunchCrashHandler();

    private readonly ILaunchGate _gate = gate ?? new NullLaunchGate();

    private readonly ILaunchHook _hook =
        hook ?? throw new ArgumentNullException(nameof(hook));

    private readonly ILaunchInteraction _interaction =
        interaction ?? throw new ArgumentNullException(nameof(interaction));

    private readonly SemaphoreSlim _startGate = new(1, 1);
    private LaunchSession? _current;

    public LaunchSession? Current => Volatile.Read(ref _current);
    public bool IsLaunching => Current is { State: LaunchState.Running };

    public Task<LaunchPreflightResult> PreflightAsync(
        LaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        return new LaunchPreflight(_interaction).CheckAsync(request, cancellationToken);
    }

    public async Task<LaunchSession?> StartAsync(LaunchRequest request)
    {
        if (!await _startGate.WaitAsync(0, request.CancellationToken).ConfigureAwait(false))
            throw new LaunchException("已有启动流程正在进行");

        try
        {
            if (Current is { State: LaunchState.Running })
                throw new LaunchException("已有启动流程正在进行");

            request = await _gate
                    .PrepareAsync(request, request.CancellationToken)
                    .ConfigureAwait(false)
                ?? throw new OperationCanceledException("启动已取消");

            var session = new LaunchSession(request);
            Volatile.Write(ref _current, session);
            try
            {
                _gate.OnStarted(session);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _current, null);
                session.Fail(ex);
                throw;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await new GameLauncher(_interaction, _hook, crashHandler: _crashHandler)
                        .RunAsync(session)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    session.Fail(ex);
                }
                finally
                {
                    if (ReferenceEquals(Current, session))
                        Volatile.Write(ref _current, null);
                }
            });
            return session;
        }
        finally
        {
            _startGate.Release();
        }
    }

    /// <summary>从应用组合根解析启动服务。</summary>
    public static IGameLaunchService Resolve()
    {
        return ApplicationRuntime.GetService<IGameLaunchService>() ?? _Fallback.Value;
    }
}