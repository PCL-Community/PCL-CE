using System.Text.Json.Nodes;

namespace PCL.Install.Selection;

/// <summary>从现有 <see cref="MinecraftInstance" /> 回填加载器选择状态、补全 LabyMod 元数据并格式化摘要。</summary>
public interface IExistingInstanceSelectionHydrator
{
    void ApplyExistingLoaders(
        MinecraftInstance instance,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags flags);

    bool TryResolveExistingLabyMod(
        MinecraftInstance instance,
        InstallLoaderSelection selection,
        JsonObject? labyModCatalog);

    string FormatInstanceLoaders(MinecraftInstance instance);

    string FormatSelectionSummary(InstallLoaderSelection selection, string? vanillaName);
}
