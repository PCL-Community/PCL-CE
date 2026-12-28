using PCL.Core.App.Localization;

namespace PCL.Install.Selection;

/// <summary>安装配置当前选择的加载器与附属组件状态。</summary>
public sealed class InstallLoaderSelection
{
    public GameDownload.DlCleanroomListEntry? Cleanroom;
    public Comp.CompFile? FabricApi;
    public string? FabricVersion;
    public GameDownload.DlForgeVersionEntry? Forge;
    public string? LabyModChannel;
    public string? LabyModCommitRef;
    public string? LabyModVersion;
    public Comp.CompFile? LegacyFabricApi;
    public string? LegacyFabricVersion;
    public GameDownload.DlLiteLoaderListEntry? LiteLoader;
    public GameDownload.DlNeoForgeListEntry? NeoForge;
    public Comp.CompFile? OptiFabric;
    public GameDownload.DlOptiFineListEntry? OptiFine;

    public bool HasAny =>
        Forge is not null
        || Cleanroom is not null
        || NeoForge is not null
        || FabricVersion is not null
        || LegacyFabricVersion is not null
        || FabricApi is not null
        || LegacyFabricApi is not null
        || OptiFabric is not null
        || OptiFine is not null
        || LiteLoader is not null
        || LabyModCommitRef is not null;

    public bool HasMainLoader =>
        Forge is not null
        || Cleanroom is not null
        || NeoForge is not null
        || FabricVersion is not null
        || LegacyFabricVersion is not null
        || LabyModCommitRef is not null
        || LabyModVersion is not null;

    public void Clear()
    {
        Forge = null;
        Cleanroom = null;
        NeoForge = null;
        FabricVersion = null;
        LegacyFabricVersion = null;
        FabricApi = null;
        LegacyFabricApi = null;
        OptiFabric = null;
        OptiFine = null;
        LiteLoader = null;
        LabyModChannel = null;
        LabyModCommitRef = null;
        LabyModVersion = null;
    }

    public void ClearMainOtherThan(
        InstallLoaderKind selected,
        InstallLoaderAutoSelectFlags? autoFlags = null)
    {
        if (selected != InstallLoaderKind.Forge)
            Forge = null;
        if (selected != InstallLoaderKind.Cleanroom)
            Cleanroom = null;
        if (selected != InstallLoaderKind.NeoForge)
            NeoForge = null;
        if (selected != InstallLoaderKind.Fabric)
        {
            FabricVersion = null;
            FabricApi = null;
            OptiFabric = null;
            if (autoFlags is not null)
            {
                autoFlags.FabricApiHandled = false;
                autoFlags.OptiFabricHandled = false;
            }
        }

        if (selected != InstallLoaderKind.LegacyFabric)
        {
            LegacyFabricVersion = null;
            LegacyFabricApi = null;
            if (autoFlags is not null)
                autoFlags.LegacyFabricApiHandled = false;
        }

        if (selected != InstallLoaderKind.LabyMod)
        {
            LabyModChannel = null;
            LabyModCommitRef = null;
            LabyModVersion = null;
        }
    }

    public void ApplyTo(McInstallRequest request)
    {
        request.forgeEntry = Forge;
        request.cleanroomEntry = Cleanroom;
        request.neoForgeEntry = NeoForge;
        request.fabricVersion = FabricVersion;
        request.legacyFabricVersion = LegacyFabricVersion;
        request.fabricApi = FabricApi;
        request.legacyFabricApi = LegacyFabricApi;
        request.optiFabric = OptiFabric;
        request.optiFineEntry = OptiFine;
        request.liteLoaderEntry = LiteLoader;
        request.labyModChannel = LabyModChannel;
        request.labyModCommitRef = LabyModCommitRef;
        request.forgeVersion = Forge?.VersionName;
        request.neoForgeVersion = NeoForge?.VersionName;
        request.cleanroomVersion = Cleanroom?.VersionName;
    }

    public string GetSuffix()
    {
        var name = "";
        if (FabricVersion is not null)
            name += $"-Fabric_{FabricVersion.Replace("+build", "")}";
        if (LegacyFabricVersion is not null)
            name += $"-LegacyFabric_{LegacyFabricVersion}";
        if (LabyModVersion is not null)
            name += $"-LabyMod_{LabyModVersion.BeforeFirst(" ").Replace(" ", "_")}"
                + (LabyModChannel == "snapshot" ? "_Snapshot" : "_Production");
        if (Forge is not null)
            name += $"-Forge_{Forge.VersionName}";
        if (NeoForge is not null)
            name += $"-NeoForge_{NeoForge.VersionName}";
        if (Cleanroom is not null)
            name += $"-Cleanroom_{Cleanroom.VersionName}";
        if (LiteLoader is not null)
            name += "-LiteLoader";
        if (OptiFine is not null)
            name += $"-OptiFine_{DisplayOptiFineVersion(OptiFine).Replace(" ", "_")}";
        return name;
    }

    public string GetLoaderInfo()
    {
        var parts = new List<string>();
        if (Forge is not null)
            parts.Add($"Forge {Forge.VersionName}");
        if (NeoForge is not null)
            parts.Add($"NeoForge {NeoForge.VersionName}");
        if (Cleanroom is not null)
            parts.Add($"Cleanroom {Cleanroom.VersionName}");
        if (FabricVersion is not null)
            parts.Add($"Fabric {FabricVersion.Replace("+build", "")}");
        if (LegacyFabricVersion is not null)
            parts.Add($"Legacy Fabric {LegacyFabricVersion}");
        if (LiteLoader is not null)
            parts.Add("LiteLoader");
        if (OptiFine is not null)
            parts.Add($"OptiFine {DisplayOptiFineVersion(OptiFine)}");
        if (LabyModVersion is not null)
            parts.Add($"LabyMod {LabyModVersion.BeforeFirst(" ")}");
        return parts.Count == 0
            ? Lang.Text("Instance.Install.NoExtraInstall")
            : string.Join(", ", parts);
    }

    public string GetInfo(string minecraftName)
    {
        var loaderInfo = GetLoaderInfo();
        return string.Equals(
            loaderInfo,
            Lang.Text("Instance.Install.NoExtraInstall"),
            StringComparison.Ordinal)
            ? minecraftName
            : $"{minecraftName}  |  {loaderInfo}";
    }

    public static string DisplayOptiFineVersion(GameDownload.DlOptiFineListEntry entry)
    {
        return (entry.DisplayName ?? entry.NameVersion ?? "")
            .Replace(entry.Inherit + " ", "")
            .Replace("HD U ", "");
    }
}
