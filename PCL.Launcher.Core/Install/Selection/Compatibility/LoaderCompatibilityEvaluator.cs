using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;

namespace PCL.Install.Selection;

/// <summary>评估加载器之间的互斥冲突、OptiFine 兼容关系与安装警告。</summary>
public sealed class LoaderCompatibilityEvaluator : ILoaderCompatibilityEvaluator
{
    public string? GetMainLoaderConflict(InstallLoaderKind kind, InstallLoaderSelection selection)
    {
        return GetMainLoaderName(kind) is null
            ? null
            : (kind, selection) switch
            {
                (not InstallLoaderKind.Forge, { Forge: not null })
                    => "Forge",
                (not InstallLoaderKind.NeoForge, { NeoForge: not null })
                    => "NeoForge",
                (not InstallLoaderKind.Cleanroom, { Cleanroom: not null })
                    => "Cleanroom",
                (not InstallLoaderKind.Fabric, { FabricVersion: not null })
                    => "Fabric",
                (not InstallLoaderKind.LegacyFabric, { LegacyFabricVersion: not null })
                    => "Legacy Fabric",
                (not InstallLoaderKind.LabyMod, { LabyModCommitRef: not null })
                    => "LabyMod",
                _
                    => null
            };
    }

    public bool IsOptiFineCompatibleWithForge(
        GameDownload.DlOptiFineListEntry optiFine,
        GameDownload.DlForgeVersionEntry forge)
    {
        if (!string.Equals(forge.Inherit ?? "", optiFine.Inherit ?? "", StringComparison.Ordinal))
            return false;
        if (optiFine.RequiredForgeVersion is null)
            return false;
        if (string.IsNullOrWhiteSpace(optiFine.RequiredForgeVersion))
            return true;
        if (optiFine.RequiredForgeVersion.Contains('.'))
            return VersionStringComparer.CompareVersion(
                    forge.version.ToString(),
                    optiFine.RequiredForgeVersion)
                == 0;
        return int.TryParse(optiFine.RequiredForgeVersion, out var revision)
            && forge.version.Revision == revision;
    }

    public bool IsOptiFineCompatibleWithNeoForge(
        GameDownload.DlOptiFineListEntry optiFine,
        GameDownload.DlNeoForgeListEntry neoForge)
    {
        if (!string.Equals(
                neoForge.Inherit ?? "",
                optiFine.Inherit ?? "",
                StringComparison.Ordinal))
            return false;
        var neoVersion = optiFine.RequiredNeoForgeVersion;
        if (neoVersion is null)
            return false;
        if (neoVersion.Contains('.'))
            return VersionStringComparer.CompareVersion(neoForge.version.ToString(), neoVersion) == 0;
        return int.TryParse(neoVersion, out var revision)
            && int.TryParse(neoForge.version.ToString().Split('.').Last(), out var last)
            && last == revision;
    }

    public InstallLoaderWarningState EvaluateWarnings(
        string? minecraftName,
        InstallLoaderSelection selection)
    {
        var optiFabricOld = false;
        var legacyOptiFabric = false;
        var optiFabric = false;

        if ((selection.FabricVersion is not null || selection.LegacyFabricVersion is not null)
            && selection.OptiFine is not null
            && selection.OptiFabric is null)
        {
            if (McLoaderVersionPolicy.RequiresOptiFabricOrigins(minecraftName))
                optiFabricOld = true;
            else if (selection.LegacyFabricVersion is not null)
                legacyOptiFabric = true;
            else
                optiFabric = true;
        }

        var modOptiFine = McLoaderVersionPolicy.ShouldWarnModOptiFine(minecraftName)
            && selection.OptiFine is not null
            && (selection.Forge is not null || selection.FabricVersion is not null);

        return new InstallLoaderWarningState(
            selection.FabricVersion is not null && selection.FabricApi is null,
            selection.LegacyFabricVersion is not null
            && selection.LegacyFabricApi is null,
            legacyOptiFabric,
            modOptiFine,
            optiFabric,
            optiFabricOld);
    }

    public IReadOnlyList<string> FormatWarnings(InstallLoaderWarningState flags)
    {
        var warnings = new List<string>();
        if (flags.FabricApi)
            warnings.Add(Lang.Text("Download.Install.Warning.FabricApi"));
        if (flags.LegacyFabricApi)
            warnings.Add(Lang.Text("Download.Install.Warning.LegacyFabricApi"));
        if (flags.OptiFabric)
            warnings.Add(Lang.Text("Download.Install.Warning.OptiFabric"));
        if (flags.OptiFabricOld)
            warnings.Add(Lang.Text("Download.Install.Warning.OptiFabricOld"));
        if (flags.LegacyOptiFabric)
            warnings.Add(Lang.Text("Download.Install.Warning.LegacyOptiFabric"));
        if (flags.ModOptiFine)
            warnings.Add(Lang.Text("Download.Install.Warning.ModOptiFine"));
        return warnings;
    }

    private static string? GetMainLoaderName(InstallLoaderKind kind)
    {
        return kind switch
        {
            InstallLoaderKind.Forge => "Forge",
            InstallLoaderKind.Cleanroom => "Cleanroom",
            InstallLoaderKind.NeoForge => "NeoForge",
            InstallLoaderKind.Fabric => "Fabric",
            InstallLoaderKind.LegacyFabric => "Legacy Fabric",
            InstallLoaderKind.LabyMod => "LabyMod",
            _ => null
        };
    }
}