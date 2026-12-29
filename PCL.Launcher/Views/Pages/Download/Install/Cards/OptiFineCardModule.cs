using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 OptiFine 卡片模块。</summary>
internal sealed class OptiFineCardModule(
    ILoaderCompatibilityEvaluator compatibility,
    ILoaderEntryFormatter<GameDownload.DlOptiFineListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.OptiFine,
        8,
        "Common.Installation.OptiFine",
        "Blocks/GrassPath.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return GameDownload.DlOptiFineListLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        return McVersionComparer.CompareVersionGe(minecraftName, "1.7.2");
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.OptiFine is { } entry
            ? InstallLoaderSelection.DisplayOptiFineVersion(entry)
            : null;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        var selection = context.Selection;
        if (selection.Cleanroom is not null || selection.LabyModCommitRef is not null)
            return Lang.Text(
                "Download.Install.Compat.IncompatibleWithLoader",
                selection.Cleanroom is not null ? "Cleanroom" : "LabyMod");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlOptiFineListLoader);
        if (loaderError is not null)
            return loaderError;

        var matching = GetVersionsForMinecraft(context.MinecraftName);
        if (selection.NeoForge is not null)
        {
            var hasNeo = false;
            var hasVersion = false;
            foreach (var version in matching)
            {
                hasVersion = true;
                if (version.RequiredNeoForgeVersion is null)
                    continue;
                hasNeo = true;
                if (compatibility.IsOptiFineCompatibleWithNeoForge(version, selection.NeoForge))
                    return null;
            }

            return Lang.Text(
                hasNeo
                    ? "Download.Install.Compat.CompatNeoForgeSpecificOnly"
                    : hasVersion
                        ? "Download.Install.Compat.IncompatibleWithForgeAndNeoForge"
                        : "Download.Install.State.NoVersion");
        }

        if (selection.Forge is not null
            && McVersionComparer.CompareVersionGe(context.MinecraftName ?? "", "1.13")
            && McVersionComparer.CompareVersionGe("1.14.3", context.MinecraftName ?? ""))
            return Lang.Text("Download.Install.Compat.IncompatibleWithLoader", "Forge");

        if (selection.FabricVersion is not null
            && McVersionComparer.CompareVersionGe(context.MinecraftName ?? "", "1.20.5")
            && selection.OptiFabric is null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithLoader", "Fabric");

        var hasMatch = false;
        var hasNeoOnly = false;
        foreach (var version in matching)
        {
            hasMatch = true;
            if (selection.Forge is null
                || compatibility.IsOptiFineCompatibleWithForge(version, selection.Forge))
                return null;
            hasNeoOnly = version.RequiredNeoForgeVersion is not null;
        }

        if (!hasMatch)
            return Lang.Text("Download.Install.State.NoVersion");

        return Lang.Text(
            hasNeoOnly
                ? "Download.Install.Compat.CompatNeoForgeSpecificOnly"
                : "Download.Install.Compat.CompatForgeSpecificOnly");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlOptiFineListLoader.output.Value;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlOptiFineListLoader.State,
            (object?)source,
            source?.Count ?? -1,
            context.Selection.Forge,
            context.Selection.NeoForge);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var versions = GetFilteredVersions(context);
        if (versions.Count == 0)
            return false;

        foreach (var version in versions)
        {
            var captured = version;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() => itemFactory.CreateItem(
                    captured,
                    captured.DisplayName ?? captured.NameVersion ?? "",
                    () => formatter.FormatInfo(captured),
                    Metadata.LogoRelativePath,
                    () => context.SelectEntry(InstallLoaderKind.OptiFine, captured),
                    [
                        itemFactory.CreateIconButton(
                            "lucide/save",
                            "Download.Version.SaveAs",
                            () => installerSaver.Save(specProvider.GetInstallerSpec(captured))),
                        itemFactory.CreateChangelogButton(() =>
                        {
                            if (specProvider.GetChangelogUrl(captured) is { } url)
                                context.OpenWebsite(url);
                        })
                    ])));
        }

        return true;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.OptiFine = (GameDownload.DlOptiFineListEntry)entry;
        autoFlags.OptiFabricHandled = false;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.OptiFine = null;
        selection.OptiFabric = null;
        autoFlags.OptiFabricHandled = false;
    }

    private static IEnumerable<GameDownload.DlOptiFineListEntry> GetVersionsForMinecraft(
        string? minecraftName)
    {
        if (string.IsNullOrEmpty(minecraftName))
            return [];

        return (GameDownload.DlOptiFineListLoader.output.Value ?? [])
            .Where(version => string.Equals(
                version.Inherit,
                minecraftName,
                StringComparison.OrdinalIgnoreCase));
    }

    private List<GameDownload.DlOptiFineListEntry> GetFilteredVersions(
        InstallLoaderCardContext context)
    {
        var versions = GetVersionsForMinecraft(context.MinecraftName)
            .Where(version => context.Selection.Forge is null
                || compatibility.IsOptiFineCompatibleWithForge(version, context.Selection.Forge))
            .Where(version => context.Selection.NeoForge is null
                || compatibility.IsOptiFineCompatibleWithNeoForge(
                    version,
                    context.Selection.NeoForge));

        return
        [
            .. versions
                .OrderBy(version => version.IsPreview)
                .ThenByDescending(
                    version => version.DisplayName ?? version.NameVersion ?? "",
                    new McVersionComparer.VersionComparer())
        ];
    }
}