using System.Text.Json.Nodes;

namespace PCL.Install.Selection;

/// <summary>从现有 <see cref="McInstance" /> 回填加载器选择状态、补全 LabyMod 元数据并格式化摘要。</summary>
public interface IExistingInstanceSelectionHydrator
{
    void ApplyExistingLoaders(
        McInstance instance,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags flags);

    bool TryResolveExistingLabyMod(
        McInstance instance,
        InstallLoaderSelection selection,
        JsonObject? labyModCatalog);

    string FormatInstanceLoaders(McInstance instance);

    string FormatSelectionSummary(InstallLoaderSelection selection, string? vanillaName);
}
