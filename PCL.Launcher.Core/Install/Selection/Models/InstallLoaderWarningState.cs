namespace PCL.Install.Selection;

/// <summary>安装加载器组合的兼容警告标记。</summary>
public sealed record InstallLoaderWarningState(
    bool FabricApi = false,
    bool LegacyFabricApi = false,
    bool LegacyOptiFabric = false,
    bool ModOptiFine = false,
    bool OptiFabric = false,
    bool OptiFabricOld = false);
