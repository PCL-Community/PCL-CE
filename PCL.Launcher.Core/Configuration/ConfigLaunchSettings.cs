using PCL.Core.App;
using PCL.Core.Minecraft.Launch;

namespace PCL;

/// <summary>把当前 Config 快照为一次启动使用的设置。</summary>
public sealed class ConfigLaunchSettings : ILaunchSettings
{
    public ConfigLaunchSettings(MinecraftInstance? instance = null)
    {
        var directory = instance?.Directory ?? string.Empty;
        DisableFileVerification = instance is not null
            && InstallerArtifactPlanner.ShouldIgnoreFileCheck(instance);
        var instanceJvmArgs = Config.Instance.JvmArgs[directory];
        JvmArgs = string.IsNullOrEmpty(instanceJvmArgs)
            ? Config.Launch.JvmArgs
            : instanceJvmArgs;
        var instanceGameArgs = Config.Instance.GameArgs[directory];
        GameArgs = string.IsNullOrEmpty(instanceGameArgs)
            ? Config.Launch.GameArgs
            : instanceGameArgs;
        ClasspathHead = Config.Instance.ClasspathHead[directory];
        var instanceType = Config.Instance.TypeInfo[directory];
        TypeInfo = string.IsNullOrEmpty(instanceType) ? Config.Launch.TypeInfo : instanceType;
        InstanceRenderer = Config.Instance.Renderer[directory];
        Renderer = Config.Launch.Renderer;
        LockMemory = Config.Launch.LockMemory;
        PreferredIpStack = Config.Launch.PreferredIpStack;
        UseDebugLog4j2Config = Config.Instance.UseDebugLof4j2Config[directory];
        UseProxy = Config.Instance.UseProxy[directory];
        ProxyAddress = UseProxy && Config.Network.HttpProxy.Type == 2
            ? Config.Network.HttpProxy.CustomAddress
            : null;
        DisableLF = Config.Launch.DisableLF || Config.Instance.DisableLF[directory];
        DisableJlw = Config.Launch.DisableJlw || Config.Instance.DisableJlw[directory];
        DisableLwjglUnsafeAgent = Config.Launch.DisableLwjglUnsafeAgent
            || Config.Instance.DisableLwjglUnsafeAgent[directory];
        GameWindowMode = Config.Launch.GameWindowMode;
        GameWindowWidth = Config.Launch.GameWindowWidth;
        GameWindowHeight = Config.Launch.GameWindowHeight;
        ServerToEnter = Config.Instance.ServerToEnter[directory];
        GlobalPreLaunchCommand = Config.Launch.PreLaunchCommand;
        GlobalPreLaunchCommandWait = Config.Launch.PreLaunchCommandWait;
        InstancePreLaunchCommand = Config.Instance.PreLaunchCommand[directory];
        InstancePreLaunchCommandWait = Config.Instance.PreLaunchCommandWait[directory];
        NoJavaw = Config.Launch.NoJavaw;
        SetGpuPreference = GpuPreferenceSettings.IsEnabled;
        ProcessPriority = Config.Launch.ProcessPriority;
        var instanceTitle = Config.Instance.Title[directory];
        Title = string.IsNullOrEmpty(instanceTitle) && !Config.Instance.UseGlobalTitle[directory]
            ? Config.Launch.Title
            : instanceTitle;
        LauncherVisibility = Config.Launch.LauncherVisibility;
        AutoChangeLanguage = Config.Tool.AutoChangeLanguage;
        SelectedJava = Config.Launch.SelectedJava;
        InstanceJava = instance is null ? null : Config.Instance.SelectedJava[directory];
        MemorySolution = instance is null ? 2 : Config.Instance.MemorySolution[directory];
        CustomMemorySize = Config.Instance.CustomMemorySize[directory];
        CustomInitialMemorySize = Config.Instance.CustomInitialMemorySize[directory];
        MemoryAllocationMode = Config.Launch.MemoryAllocationMode;
        GlobalMemorySize = Config.Launch.CustomMemorySize;
        GlobalInitialMemorySize = Config.Launch.CustomInitialMemorySize;
        LoginRequirement = Config.InstanceAuth.LoginRequirementSolution[directory];
        AuthServerAddress = Config.InstanceAuth.AuthServerAddress[directory];
        PreferOfficialSource = GameDownload.DlSourcePreferMojang;
        SuppressNonAsciiPathWarning = States.Hint.NonAsciiGamePath;
    }

    public bool DisableFileVerification { get; }
    public string LauncherVersion => LauncherCommon.VersionBaseName;
    public string LauncherBranch => LauncherCommon.VersionBranchName;
    public string JvmArgs { get; }
    public string GameArgs { get; }
    public string ClasspathHead { get; }
    public string TypeInfo { get; }
    public int InstanceRenderer { get; }
    public int Renderer { get; }
    public bool LockMemory { get; }
    public JvmPreferredIpStack PreferredIpStack { get; }
    public bool UseDebugLog4j2Config { get; }
    public bool UseProxy { get; }
    public string? ProxyAddress { get; }
    public bool DisableLF { get; }
    public bool DisableJlw { get; }
    public bool DisableLwjglUnsafeAgent { get; }
    public GameWindowSizeMode GameWindowMode { get; }
    public double GameWindowWidth { get; }
    public double GameWindowHeight { get; }
    public string? ServerToEnter { get; }
    public string GlobalPreLaunchCommand { get; }
    public bool GlobalPreLaunchCommandWait { get; }
    public string InstancePreLaunchCommand { get; }
    public bool InstancePreLaunchCommandWait { get; }
    public bool NoJavaw { get; }
    public bool SetGpuPreference { get; }
    public GameProcessPriority ProcessPriority { get; }
    public string Title { get; }
    public LauncherVisibility LauncherVisibility { get; }
    public bool AutoChangeLanguage { get; }
    public string? SelectedJava { get; }
    public string? InstanceJava { get; }
    public int MemorySolution { get; }
    public int CustomMemorySize { get; }
    public int CustomInitialMemorySize { get; }
    public int MemoryAllocationMode { get; }
    public int GlobalMemorySize { get; }
    public int GlobalInitialMemorySize { get; }
    public int LoginRequirement { get; }
    public string? AuthServerAddress { get; }
    public bool PreferOfficialSource { get; }
    public bool SuppressNonAsciiPathWarning { get; }

    public void RememberNonAsciiPathWarning()
    {
        States.Hint.NonAsciiGamePath = true;
    }
}