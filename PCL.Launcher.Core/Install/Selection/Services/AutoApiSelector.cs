using PCL.Core.Minecraft.Versioning;

namespace PCL.Install.Selection;

/// <summary>根据当前主加载器与 OptiFine 选择自动补全缺失的附属 API。</summary>
public sealed class AutoApiSelector(ICompFileCompatibilityFilter compFilter) : IAutoApiSelector
{
    public IReadOnlyList<InstallLoaderKind> TryAutoSelect(
        string? minecraftName,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags flags,
        IEnumerable<Comp.CompFile>? fabricApiFiles,
        IEnumerable<Comp.CompFile>? legacyFabricApiFiles,
        IEnumerable<Comp.CompFile>? optiFabricFiles)
    {
        if (string.IsNullOrEmpty(minecraftName))
            return [];

        var selected = new List<InstallLoaderKind>();

        if (selection.FabricVersion is not null
            && selection.FabricApi is null
            && !flags.FabricApiHandled)
        {
            var file = compFilter.FilterCompatible(fabricApiFiles, minecraftName).FirstOrDefault();
            if (file is not null)
            {
                selection.FabricApi = file;
                flags.FabricApiHandled = true;
                selected.Add(InstallLoaderKind.FabricApi);
                LauncherCommon.Log($"[Install] 已自动选择 Fabric API：{file.DisplayName}");
            }
        }

        if (selection.LegacyFabricVersion is not null
            && selection.LegacyFabricApi is null
            && !flags.LegacyFabricApiHandled)
        {
            var file = compFilter.FilterCompatible(legacyFabricApiFiles, minecraftName)
                .FirstOrDefault();
            if (file is not null)
            {
                selection.LegacyFabricApi = file;
                flags.LegacyFabricApiHandled = true;
                selected.Add(InstallLoaderKind.LegacyFabricApi);
                LauncherCommon.Log($"[Install] 已自动选择 Legacy Fabric API：{file.DisplayName}");
            }
        }

        if (selection.FabricVersion is not null
            && selection.OptiFine is not null
            && selection.OptiFabric is null
            && !flags.OptiFabricHandled
            && !McLoaderVersionPolicy.RequiresOptiFabricOrigins(minecraftName))
        {
            var file = compFilter.FilterCompatible(optiFabricFiles, minecraftName).FirstOrDefault();
            if (file is not null)
            {
                selection.OptiFabric = file;
                flags.OptiFabricHandled = true;
                selected.Add(InstallLoaderKind.OptiFabric);
                LauncherCommon.Log($"[Install] 已自动选择 OptiFabric：{file.DisplayName}");
            }
        }

        return selected;
    }
}
