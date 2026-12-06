using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.Platform;

namespace PCL.Platform;

/// <summary>按平台注册 OS 原生服务。</summary>
public static class PlatformServiceRegistration
{
    public static IServiceCollection AddPlatformServices(
        this IServiceCollection services,
        PlatformKind kind)
    {
        services.AddSingleton<IExternalCommandRunner, ExternalCommandRunner>();
        services.AddSingleton<IElevationService, PlatformElevationService>();
        services.AddSingleton<IProcessLauncher, PlatformProcessLauncher>();
        services.AddSingleton<IProcessRelauncher>(_ => new PlatformProcessRelauncher(kind));
        services.AddSingleton<IMacOsExternalUpdater, NoOpMacOsExternalUpdater>();

        services.AddSingleton<ISystemProxyProvider>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsSystemProxyProvider();
            if (kind == PlatformKind.Linux) return new LinuxSystemProxyProvider();
            if (kind == PlatformKind.MacOs) return new MacOsSystemProxyProvider();
            throw _Throw(kind);
        });
        services.AddSingleton<IWindowInterop>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsWindowInterop(),
            PlatformKind.Linux => new LinuxWindowInterop(),
            PlatformKind.MacOs => new MacOsWindowInterop(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IShortcutService>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsShortcutService();
            if (_IsLinux(kind)) return new LinuxShortcutService();
            if (_IsMacOs(kind)) return new MacOsShortcutService();
            throw _Throw(kind);
        });
        services.AddSingleton<IJavaPlatformInfo>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsJavaPlatformInfo();
            if (kind == PlatformKind.Linux) return new LinuxJavaPlatformInfo();
            if (kind == PlatformKind.MacOs) return new MacOsJavaPlatformInfo();
            throw _Throw(kind);
        });
        services.AddSingleton<IProcessCleanupService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsProcessCleanupService(),
            PlatformKind.Linux or PlatformKind.MacOs => new PosixProcessCleanupService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IGpuPreferenceService>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsGpuPreferenceService();
            if (kind is PlatformKind.Linux or PlatformKind.MacOs)
                return new UnsupportedGpuPreferenceService();
            throw _Throw(kind);
        });
        services.AddSingleton<IScrollGestureService>(_ => kind switch
        {
            PlatformKind.MacOs => new MacOsScrollGestureService(),
            PlatformKind.Windows or PlatformKind.Linux => UnsupportedScrollGestureService.Instance,
            _ => throw _Throw(kind)
        });
        services.AddSingleton<ILaunchEnvironmentService>(_ => kind switch
        {
            PlatformKind.Linux => new LinuxLaunchEnvironmentService(),
            PlatformKind.Windows or PlatformKind.MacOs => new UnsupportedLaunchEnvironmentService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<ISystemFacts>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsSystemFacts();
            if (kind == PlatformKind.Linux) return new LinuxSystemFacts();
            if (kind == PlatformKind.MacOs) return new MacOsSystemFacts();
            throw _Throw(kind);
        });
        services.AddSingleton<IRuntimeEnvironmentService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsRuntimeEnvironmentService(),
            PlatformKind.Linux => new LinuxRuntimeEnvironmentService(),
            PlatformKind.MacOs => new MacOsRuntimeEnvironmentService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IHardwareInfo>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsHardwareInfo();
            if (kind == PlatformKind.Linux) return new LinuxHardwareInfo();
            if (kind == PlatformKind.MacOs) return new MacOsHardwareInfo();
            throw _Throw(kind);
        });
        services.AddSingleton<IShellLauncher>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsShellLauncher(),
            PlatformKind.Linux => new PosixShellLauncher("xdg-open"),
            PlatformKind.MacOs => new PosixShellLauncher("open"),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IRegionSignalProvider>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsRegionSignalProvider(),
            PlatformKind.Linux or PlatformKind.MacOs => new PosixRegionSignalProvider(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IRecycleBinService>(_ =>
        {
            if (kind == PlatformKind.Windows) return new WindowsRecycleBinService();
            if (_IsLinux(kind)) return new LinuxRecycleBinService();
            if (kind == PlatformKind.MacOs) return new MacOsRecycleBinService();
            throw _Throw(kind);
        });
        services.AddSingleton<IFatalDialogService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsFatalDialogService(),
            PlatformKind.Linux => new LinuxFatalDialogService(),
            PlatformKind.MacOs => new MacOsFatalDialogService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IKeyProtectorFactory>(_ =>
        {
            if (_IsWindows(kind)) return new WindowsKeyProtectorFactory();
            if (kind is PlatformKind.Linux or PlatformKind.MacOs)
                return new UnixKeyProtectorFactory();
            throw _Throw(kind);
        });
        services.AddSingleton<IPlatformPathService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsPlatformPathService(),
            PlatformKind.Linux => new LinuxPlatformPathService(),
            PlatformKind.MacOs => new MacOsPlatformPathService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<ILaunchScriptService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsLaunchScriptService(),
            PlatformKind.Linux => new PosixLaunchScriptService(".sh"),
            PlatformKind.MacOs => new PosixLaunchScriptService(".command"),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IServerLaunchScriptService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsServerLaunchScriptService(),
            PlatformKind.Linux => new PosixServerLaunchScriptService(".sh"),
            PlatformKind.MacOs => new PosixServerLaunchScriptService(".command"),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IShellCommandService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsShellCommandService(),
            PlatformKind.Linux or PlatformKind.MacOs => new PosixShellCommandService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IProcessEnvironmentService>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsProcessEnvironmentService(),
            PlatformKind.Linux or PlatformKind.MacOs => new PosixProcessEnvironmentService(),
            _ => throw _Throw(kind)
        });
        services.AddSingleton<IMinecraftPlatformRules>(_ => kind switch
        {
            PlatformKind.Windows => new WindowsMinecraftPlatformRules(),
            PlatformKind.Linux => new LinuxMinecraftPlatformRules(),
            PlatformKind.MacOs => new MacOsMinecraftPlatformRules(),
            _ => throw _Throw(kind)
        });
        return services;
    }

    [SupportedOSPlatformGuard("windows")]
    private static bool _IsWindows(PlatformKind kind)
    {
        return kind == PlatformKind.Windows;
    }

    [SupportedOSPlatformGuard("linux")]
    private static bool _IsLinux(PlatformKind kind)
    {
        return kind == PlatformKind.Linux;
    }

    [SupportedOSPlatformGuard("macos")]
    private static bool _IsMacOs(PlatformKind kind)
    {
        return kind == PlatformKind.MacOs;
    }

    private static PlatformNotSupportedException _Throw(PlatformKind kind)
    {
        return new PlatformNotSupportedException($"Platform {kind.ToString()} is not supported.");
    }
}