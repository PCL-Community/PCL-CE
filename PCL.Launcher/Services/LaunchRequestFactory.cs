using PCL.Core.Minecraft;
using PCL.Core.Minecraft.Launch;

namespace PCL.Services;

/// <summary>把实例模型转换为核心启动请求。</summary>
public static class LaunchRequestFactory
{
    public static double GetRam(MinecraftInstance instance)
    {
        return MemoryAllocator.GetRam(
            instance,
            !JavaPreferenceService.IsGameSet64BitJava(JavaService.JavaManager, instance),
            new ConfigLaunchSettings(instance));
    }

    public static double? GetInitialRam(MinecraftInstance instance)
    {
        return MemoryAllocator.GetInitialRam(
            instance,
            !JavaPreferenceService.IsGameSet64BitJava(JavaService.JavaManager, instance),
            new ConfigLaunchSettings(instance));
    }

    public static LaunchSession? Start(
        MinecraftInstance instance,
        LaunchOverrides? overrides = null,
        string? exportScriptPath = null,
        bool captureLiveLog = false)
    {
        var finalOverrides = LaunchPolicy.Run(overrides ?? new LaunchOverrides());
        return finalOverrides is null
            ? null
            : GameLaunchService
                .Resolve()
                .Start(
                    Create(instance, finalOverrides, exportScriptPath, captureLiveLog));
    }

    public static LaunchRequest Create(
        MinecraftInstance instance,
        LaunchOverrides? overrides = null,
        string? exportScriptPath = null,
        bool captureLiveLog = false)
    {
        return new LaunchRequest(
            instance.GameDirectory,
            instance.Directory,
            instance.Name)
        {
            Overrides = overrides ?? new LaunchOverrides(),
            Isolation = MinecraftInstanceService.CreateIsolationSettings(instance.Directory),
            Settings = new ConfigLaunchSettings(instance),
            ExportScriptPath = exportScriptPath,
            CaptureLiveLog = captureLiveLog
        };
    }
}