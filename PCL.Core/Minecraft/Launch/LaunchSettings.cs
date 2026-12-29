using PCL.Core.App;

namespace PCL.Core.Minecraft.Launch;

/// <summary>一次启动使用的配置快照。</summary>
public interface ILaunchSettings
{
    bool DisableFileVerification => false;
    string LauncherVersion => Basics.VersionName;
    string LauncherBranch => string.Empty;
    string JvmArgs { get; }
    string GameArgs { get; }
    string ClasspathHead { get; }
    string TypeInfo { get; }
    int InstanceRenderer { get; }
    int Renderer { get; }
    bool LockMemory { get; }
    JvmPreferredIpStack PreferredIpStack { get; }
    bool UseDebugLog4j2Config { get; }
    bool UseProxy { get; }
    string? ProxyAddress { get; }
    bool DisableLF { get; }
    bool DisableJlw { get; }
    bool DisableLwjglUnsafeAgent { get; }
    GameWindowSizeMode GameWindowMode { get; }
    double GameWindowWidth { get; }
    double GameWindowHeight { get; }
    string? ServerToEnter { get; }
    string GlobalPreLaunchCommand { get; }
    bool GlobalPreLaunchCommandWait { get; }
    string InstancePreLaunchCommand { get; }
    bool InstancePreLaunchCommandWait { get; }
    bool NoJavaw { get; }
    bool SetGpuPreference { get; }
    GameProcessPriority ProcessPriority { get; }
    string Title { get; }
    LauncherVisibility LauncherVisibility { get; }
    bool AutoChangeLanguage { get; }
    string? SelectedJava { get; }
    string? InstanceJava { get; }
    int MemorySolution { get; }
    int CustomMemorySize { get; }
    int CustomInitialMemorySize { get; }
    int MemoryAllocationMode { get; }
    int GlobalMemorySize { get; }
    int GlobalInitialMemorySize { get; }
    int LoginRequirement { get; }
    string? AuthServerAddress { get; }
    bool PreferOfficialSource { get; }
    bool SuppressNonAsciiPathWarning { get; }
    void RememberNonAsciiPathWarning();
}

/// <summary>测试与最小宿主使用的默认启动设置。</summary>
public sealed class DefaultLaunchSettings : ILaunchSettings
{
    public static DefaultLaunchSettings Instance { get; } = new();

    public bool DisableFileVerification { get; init; }
    public string JvmArgs => string.Empty;
    public string GameArgs => string.Empty;
    public string ClasspathHead => string.Empty;
    public string TypeInfo => "release";
    public int InstanceRenderer => 0;
    public int Renderer => 0;
    public bool LockMemory => false;
    public JvmPreferredIpStack PreferredIpStack => JvmPreferredIpStack.Default;
    public bool UseDebugLog4j2Config => false;
    public bool UseProxy => false;
    public string? ProxyAddress => null;
    public bool DisableLF => false;
    public bool DisableJlw => false;
    public bool DisableLwjglUnsafeAgent => false;
    public GameWindowSizeMode GameWindowMode => GameWindowSizeMode.Default;
    public double GameWindowWidth => 854d;
    public double GameWindowHeight => 480d;
    public string? ServerToEnter => null;
    public string GlobalPreLaunchCommand => string.Empty;
    public bool GlobalPreLaunchCommandWait => false;
    public string InstancePreLaunchCommand => string.Empty;
    public bool InstancePreLaunchCommandWait => false;
    public bool NoJavaw => false;
    public bool SetGpuPreference => false;
    public GameProcessPriority ProcessPriority => GameProcessPriority.Normal;
    public string Title => string.Empty;
    public LauncherVisibility LauncherVisibility => LauncherVisibility.DoNothing;
    public bool AutoChangeLanguage => false;
    public string? SelectedJava { get; init; }
    public string? InstanceJava => null;
    public int MemorySolution => 0;
    public int CustomMemorySize => 0;
    public int CustomInitialMemorySize => 0;
    public int MemoryAllocationMode => 0;
    public int GlobalMemorySize => 0;
    public int GlobalInitialMemorySize => 0;
    public int LoginRequirement => 0;
    public string? AuthServerAddress => null;
    public bool PreferOfficialSource => true;
    public bool SuppressNonAsciiPathWarning => false;

    public void RememberNonAsciiPathWarning()
    {
    }
}