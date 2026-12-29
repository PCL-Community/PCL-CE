namespace PCL.Install.Selection;

/// <summary>管理实例修改页中的本地附属 API 文件扫描、哈希匹配、跳过未变更安装与旧文件清理。</summary>
public interface IInstanceLocalApiManager
{
    ExistingInstanceApiSnapshot Scan(
        MinecraftInstance instance,
        List<Comp.CompFile>? fabricApiCatalog,
        List<Comp.CompFile>? legacyFabricApiCatalog,
        List<Comp.CompFile>? optiFabricCatalog);

    bool ApplyMatchedApis(
        MinecraftInstance instance,
        ExistingInstanceApiSnapshot snapshot,
        InstallLoaderSelection selection,
        List<Comp.CompFile>? fabricApiCatalog,
        List<Comp.CompFile>? legacyFabricApiCatalog,
        List<Comp.CompFile>? optiFabricCatalog);

    void StripUnchangedApiDownloads(
        McInstallRequest request,
        InstallLoaderSelection selection,
        ExistingInstanceApiSnapshot snapshot);

    void DeleteReplacedApiFiles(
        InstallLoaderSelection selection,
        ExistingInstanceApiSnapshot snapshot);

    void DeleteNonIsolatedLabyModFolder(MinecraftInstance instance);
}
