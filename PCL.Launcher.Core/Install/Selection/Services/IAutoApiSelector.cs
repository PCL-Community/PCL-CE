namespace PCL.Install.Selection;

/// <summary>按当前加载器选择自动匹配并勾选 Fabric API / Legacy Fabric API / OptiFabric。</summary>
public interface IAutoApiSelector
{
    IReadOnlyList<InstallLoaderKind> TryAutoSelect(
        string? minecraftName,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags flags,
        IEnumerable<Comp.CompFile>? fabricApiFiles,
        IEnumerable<Comp.CompFile>? legacyFabricApiFiles,
        IEnumerable<Comp.CompFile>? optiFabricFiles);
}
