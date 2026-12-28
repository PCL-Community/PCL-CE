using System.Text.Json.Nodes;
using PCL.Core.App.Localization;

namespace PCL.Install.Selection;

/// <summary>将现有实例的加载器信息还原至 <see cref="InstallLoaderSelection" /> 并格式化对比摘要。</summary>
public sealed class ExistingInstanceSelectionHydrator : IExistingInstanceSelectionHydrator
{
    private static readonly string[] LabyModChannels = ["production", "snapshot"];

    public void ApplyExistingLoaders(
        MinecraftInstance instance,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags flags)
    {
        var info = instance.Info;
        selection.Clear();

        if (info.HasCleanroom)
        {
            selection.Cleanroom = new GameDownload.DlCleanroomListEntry(info.Cleanroom ?? "");
        }
        else if (info.HasForge)
        {
            selection.Forge = new GameDownload.DlForgeVersionEntry(
                info.Forge ?? "",
                null,
                info.VanillaName)
            {
                Category = "installer",
                Inherit = info.VanillaName
            };
        }
        else if (info.HasLegacyFabric)
        {
            selection.LegacyFabricVersion = info.LegacyFabric;
        }
        else if (info.HasFabric)
        {
            selection.FabricVersion = info.Fabric;
        }
        else if (info.HasLabyMod)
        {
            var (version, channel) = ParseLabyMod(info.LabyMod);
            selection.LabyModChannel = channel ?? "production";
            selection.LabyModVersion = version;
        }
        else if (info.HasNeoForge)
        {
            var version = info.NeoForge ?? "";
            selection.NeoForge = new GameDownload.DlNeoForgeListEntry(
                info.VanillaName == "1.20.1" && !version.StartsWith("1.20.1-", StringComparison.Ordinal)
                    ? $"1.20.1-{version}"
                    : version);
        }

        if (info.HasOptiFine)
        {
            var raw = info.OptiFine ?? "";
            var normalized = raw.StartsWith("HD_U", StringComparison.OrdinalIgnoreCase)
                ? raw
                : $"HD_U_{raw}";
            var isPreview = raw.Contains("pre", StringComparison.OrdinalIgnoreCase);
            selection.OptiFine = new GameDownload.DlOptiFineListEntry
            {
                DisplayName = $"{info.VanillaName} {raw.Replace("_", " ")}",
                IsPreview = isPreview,
                Inherit = info.VanillaName,
                NameVersion = $"{info.VanillaName}-OptiFine_{normalized}",
                NameFile =
                    $"{(isPreview ? "preview_" : "")}OptiFine_{info.VanillaName}_{normalized}.jar"
            };
        }

        if (info.HasLiteLoader)
            selection.LiteLoader = new GameDownload.DlLiteLoaderListEntry
            {
                Inherit = info.VanillaName
            };

        flags.MarkAllHandled();
    }

    private static (string? Version, string? Channel) ParseLabyMod(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return (null, null);

        var parts = value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        return (parts[0], parts.ElementAtOrDefault(1)?.ToLowerInvariant());
    }

    public bool TryResolveExistingLabyMod(
        MinecraftInstance instance,
        InstallLoaderSelection selection,
        JsonObject? labyModCatalog)
    {
        if (!instance.Info.HasLabyMod
            || selection.LabyModVersion is null
            || !string.IsNullOrEmpty(selection.LabyModCommitRef)
            || labyModCatalog is null)
            return false;

        var (existingVersion, existingChannel) = ParseLabyMod(instance.Info.LabyMod);
        if (string.IsNullOrEmpty(existingVersion))
            return false;

        foreach (var channel in LabyModChannels)
        {
            if (existingChannel is not null && channel != existingChannel)
                continue;
            if (labyModCatalog[channel] is not JsonObject channelNode)
                continue;
            if (channelNode["minecraftVersions"] is not JsonArray minecraftVersions
                || !minecraftVersions
                    .OfType<JsonObject>()
                    .Any(version => string.Equals(
                        version["version"]?.ToString(),
                        instance.Info.VanillaName,
                        StringComparison.OrdinalIgnoreCase)))
                continue;

            var version = channelNode["labyModVersion"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(version)
                || (!string.Equals(version, existingVersion, StringComparison.OrdinalIgnoreCase)
                    && !version.StartsWith(existingVersion, StringComparison.OrdinalIgnoreCase)))
                continue;

            var commitRef = channelNode["commitReference"]?.ToString();
            if (string.IsNullOrEmpty(commitRef))
                continue;

            selection.LabyModChannel = channel;
            selection.LabyModCommitRef = commitRef;
            return true;
        }

        return false;
    }

    public string FormatInstanceLoaders(MinecraftInstance instance)
    {
        var info = instance.Info;
        var loaders = new List<string>();
        if (info.HasForge)
            loaders.Add($"Forge {info.Forge ?? string.Empty}");
        if (info.HasNeoForge)
            loaders.Add($"NeoForge {info.NeoForge ?? string.Empty}");
        if (info.HasCleanroom)
            loaders.Add($"Cleanroom {info.Cleanroom ?? string.Empty}");
        if (info.HasFabric)
            loaders.Add($"Fabric {(info.Fabric ?? string.Empty).Replace("+build", "")}");
        if (info.HasLegacyFabric)
            loaders.Add($"Legacy Fabric {info.LegacyFabric ?? string.Empty}");
        if (info.HasLiteLoader)
            loaders.Add("LiteLoader");
        if (info.HasOptiFine)
            loaders.Add($"OptiFine {FormatOptiFine(info.OptiFine)}");
        if (info.HasLabyMod)
            loaders.Add($"LabyMod {ParseLabyMod(info.LabyMod).Version}");

        if (info.HasQuilt)
            loaders.Add($"Quilt {info.Quilt ?? string.Empty}");

        return loaders.Count == 0
            ? Lang.Text("Instance.Install.NoExtraInstall")
            : string.Join(", ", loaders);
    }

    public string FormatSelectionSummary(InstallLoaderSelection selection, string? vanillaName)
    {
        var parts = new List<string>
        {
            vanillaName ?? ""
        };
        AddLoader(
            parts,
            "Common.Installation.Fabric",
            selection.FabricVersion?.Replace("+build", ""));
        AddLoader(parts, "Common.Installation.LegacyFabric", selection.LegacyFabricVersion);
        AddLoader(parts, "Common.Installation.Forge", selection.Forge?.VersionName);
        AddLoader(parts, "Common.Installation.NeoForge", selection.NeoForge?.VersionName);
        AddLoader(parts, "Common.Installation.Cleanroom", selection.Cleanroom?.VersionName);
        AddLoader(parts, "Common.Installation.LabyMod", selection.LabyModVersion);
        if (selection.OptiFine is not null)
        {
            var display = selection.OptiFine.DisplayName ?? "";
            if (!string.IsNullOrEmpty(vanillaName))
                display = display.Replace(vanillaName + " ", "");
            AddLoader(parts, "Common.Installation.OptiFine", display);
        }

        if (selection.LiteLoader is not null)
            parts.Add(Lang.Text("Common.Installation.LiteLoader"));
        if (parts.Count == 1)
            parts.Add(Lang.Text("Instance.Install.NoExtraInstall"));
        return string.Join("  |  ", parts);
    }

    private static string FormatOptiFine(string? rawVersion)
    {
        var version = rawVersion ?? string.Empty;
        if (!version.StartsWith("HD_U", StringComparison.OrdinalIgnoreCase))
            version = $"HD_U_{version}";
        return version.Replace("HD_U_", "").Replace("_", " ");
    }

    private static void AddLoader(List<string> parts, string nameKey, string? version)
    {
        if (!string.IsNullOrWhiteSpace(version))
            parts.Add($"{Lang.Text(nameKey)} {version}");
    }
}
