using System.Threading.Tasks;
using PCL.Core.App.IoC;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Java.Scanner;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft;

[LifecycleService(LifecycleState.Loaded, Priority = int.MaxValue)]
[LifecycleScope("java", "Java 管理")]
public sealed partial class JavaService
{
    private readonly Task<JavaManager> _discovery = Task.Run(_DiscoverAsync);
    private static JavaManager? _javaManager;
    public static JavaManager JavaManager => _javaManager!;

    private static async Task<JavaManager> _DiscoverAsync()
    {
        var manager = new JavaManager(
            ApplicationRuntime.Current.Platform.Java.CreateParser(),
            _CreateScanners());
        await manager.InitializeAsync().ConfigureAwait(false);
        return manager;
    }

    [LifecycleStart]
    private async Task _StartAsync()
    {
        if (_javaManager is not null) return;
        Context.Info("Initializing Java Manager...");
        _javaManager = await _discovery.ConfigureAwait(false);

        var logInfo = string.Join("\n\t", _javaManager.GetSortedJavaList());
        Context.Info($"Finished to scan java: \n\t{logInfo}");
    }

    private static IJavaScanner[] _CreateScanners()
    {
        return ApplicationRuntime.Current.Platform.Java.CreateScanners();
    }

    [LifecycleStop]
    private static void _Stop()
    {
        if (_javaManager is null) return;

        _javaManager.SaveConfig();
        _javaManager = null;
    }
}