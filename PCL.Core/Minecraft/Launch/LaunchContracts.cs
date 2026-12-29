using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Profile.Authentication;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

public enum LaunchStage
{
    Preflight,
    Authenticating,
    ResolvingJava,
    PlanningFiles,
    DownloadingLibraries,
    DownloadingAssets,
    BuildingArguments,
    ExtractingNatives,
    PreparingEnvironment,
    RunningPreLaunch,
    StartingProcess,
    WaitingForWindow,
    Completed,
    Failed,
    Cancelled
}

public enum LaunchState
{
    Idle,
    Running,
    Completed,
    Failed,
    Cancelled
}

public enum LaunchHintKind
{
    Info,
    Success,
    Warning,
    Error
}

public enum NonAsciiPathDecision
{
    Continue,
    ContinueAndRemember,
    Abort
}

public sealed record LaunchCredential(
    string Name,
    string Uuid,
    string AccessToken,
    string ClientToken,
    string Type,
    string? Server = null,
    string? ProfileJson = null)
{
    public static string UserType => "msa";
}

public sealed record LaunchOverrides
{
    public List<string> ExtraGameArguments { get; init; } = [];
    public string? ServerAddress { get; init; }
    public string? WorldName { get; init; }
    public string? WindowTitle { get; init; }
    public bool? NoJavaw { get; init; }
    public bool? UseDemoMode { get; init; }
    public double WindowScale { get; init; } = 1d;
    public double? LauncherWindowWidth { get; init; }
    public double? LauncherWindowHeight { get; init; }
    public bool SkipFileProvisioning { get; init; }
}

public sealed record LaunchRequest(
    string GameDirectory,
    string InstanceDirectory,
    string InstanceName)
{
    public LaunchCredential? Account { get; init; }
    public JavaEntry? Java { get; init; }
    public LaunchOverrides Overrides { get; init; } = new();
    public bool CaptureLiveLog { get; init; }
    public string? ExportScriptPath { get; init; }
    public InstanceIsolationSettings Isolation { get; init; } = InstanceIsolationSettings.Default;
    public ILaunchSettings Settings { get; init; } = DefaultLaunchSettings.Instance;
    public CancellationToken CancellationToken { get; init; }
}

public sealed record LaunchProgress(
    LaunchStage Stage,
    double Fraction,
    string? Message = null)
{
    public LaunchProgress Normalize()
    {
        return this with
        {
            Fraction = Math.Clamp(Fraction, 0d, 1d)
        };
    }
}

public sealed record LaunchResult(
    bool Success,
    bool Cancelled,
    int? ExitCode,
    Exception? Error,
    TimeSpan Duration);

public sealed class LaunchStateChangedEventArgs(
    LaunchState oldState,
    LaunchState newState,
    LaunchStage stage)
    : EventArgs
{
    public LaunchState OldState { get; } = oldState;
    public LaunchState NewState { get; } = newState;
    public LaunchStage Stage { get; } = stage;
}

public sealed class LaunchLogEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}

public interface ILaunchInteraction
{
    Task<NonAsciiPathDecision> ConfirmNonAsciiPathAsync(
        string instanceName,
        CancellationToken cancellationToken);

    Task<bool> ConfirmJavaDownloadAsync(
        string javaVersion,
        CancellationToken cancellationToken);

    AuthenticationRequest CreateMicrosoftLoginRequest()
    {
        return new AuthenticationRequest
        {
            AuthorizationPrompt = ApplicationRuntime.GetService<IAuthorizationPrompt>()
        };
    }

    Task<bool> ConfirmMicrosoftRefreshFailureAsync(
        Exception error,
        CancellationToken cancellationToken);

    bool HandleMicrosoftAuthenticationError(IdentityModelAuthenticationException exception);

    Task<int?> SelectProfileAsync(
        IReadOnlyList<string> candidates,
        CancellationToken cancellationToken);

    void ShowHint(string message, LaunchHintKind kind);
    void OpenUrl(string url);
}

public interface ILaunchHook
{
    ValueTask OnProcessStartedAsync(
        LaunchSession session,
        CancellationToken cancellationToken);

    ValueTask OnWindowReadyAsync(
        LaunchSession session,
        CancellationToken cancellationToken);

    ValueTask OnCompletedAsync(
        LaunchSession session,
        LaunchResult result,
        CancellationToken cancellationToken);
}

public sealed class NullLaunchInteraction : ILaunchInteraction
{
    public Task<NonAsciiPathDecision> ConfirmNonAsciiPathAsync(
        string instanceName,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(NonAsciiPathDecision.Continue);
    }

    public Task<bool> ConfirmJavaDownloadAsync(
        string javaVersion,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }

    public Task<bool> ConfirmMicrosoftRefreshFailureAsync(
        Exception error,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }

    public bool HandleMicrosoftAuthenticationError(IdentityModelAuthenticationException exception)
    {
        return false;
    }

    public Task<int?> SelectProfileAsync(
        IReadOnlyList<string> candidates,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<int?>(null);
    }

    public void ShowHint(string message, LaunchHintKind kind)
    {
    }

    public void OpenUrl(string url)
    {
    }
}

public sealed class NullLaunchHook : ILaunchHook
{
    public ValueTask OnProcessStartedAsync(
        LaunchSession session,
        CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask OnWindowReadyAsync(LaunchSession session, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCompletedAsync(
        LaunchSession session,
        LaunchResult result,
        CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }
}

public sealed class LaunchException(
    string message,
    Exception? inner = null)
    : Exception(message, inner);