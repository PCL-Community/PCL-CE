using System.Diagnostics;
using System.Runtime;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.App.IoC;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.UI.Game;
using PCL.Navigation;
using PCL.Platform;
using PCL.UI;
using PCL.Views;

namespace PCL;

internal static class Program
{
    /// <summary>程序启动点。</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--configure-system-source", var channel])
        {
            Environment.ExitCode = LinuxRepositorySetup
                .ConfigureAsync(channel)
                .GetAwaiter()
                .GetResult();
            return;
        }

        var platform = PlatformDetector.Detect();

        PlatformStartup.Initialize(platform, args);

        var applicationServices = PlatformRegistration.Register(platform);
        var dataPath = GpuPreferenceCommand.IsRequested(args)
            ? null
            : Task.Run(static () => Paths.Data);
        var serviceProvider = LauncherServiceRegistration.Build(applicationServices);
        if (dataPath is not null) StartupService.PrepareDeviceInfo(dataPath);

        if (StartupCommandHandler.TryHandle(args, serviceProvider))
            return;

        var useJitProfiles = Environment.ProcessorCount > 1 && !Debugger.IsAttached;
        if (useJitProfiles)
        {
            ProfileOptimization.SetProfileRoot(Paths.SharedLocalData);
            ProfileOptimization.StartProfile("Startup.jitprofile");
        }

        var builder = PlatformStartup.Configure(platform);
        PageRegistry.Initialize(serviceProvider.GetRequiredService<PageHostFactory>());

        AnimationRegistration.Register();
        GameWatcherUiRegistration.Register();

        ApplicationService.Loading = () =>
            new ApplicationHost(() => builder.StartWithClassicDesktopLifetime(args));

        MainWindowService.Loading = () =>
        {
            var window = new MainWindow();
            if (useJitProfiles)
                ProfileOptimization.StartProfile("Window.jitprofile");
            PlatformStartup.Shell.OnWindowCreating(window);
            var context = new WindowContext(window);
            window.InitializeContext(context);
            return context.Host;
        };

        Lifecycle.OnInitialize();
    }

    /// <summary>界面配置入口，同时供可视化设计器使用。</summary>
    public static AppBuilder BuildAvaloniaApp()
    {
        return PlatformStartup.Configure(PlatformDetector.Detect());
    }
}