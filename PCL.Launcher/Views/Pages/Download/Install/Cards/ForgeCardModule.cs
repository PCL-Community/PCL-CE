using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.Install.Selection;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Forge 加载器卡片模块。</summary>
internal sealed class ForgeCardModule(
    ILoaderCompatibilityEvaluator compatibility,
    ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlForgeVersionEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlForgeVersionEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.Forge,
        0,
        "Common.Installation.Forge",
        "Blocks/Anvil.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase? GetListLoader(InstallLoaderCardContext context)
    {
        return context.ForgeLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        return McInstanceInfo.IsFormatFit(minecraftName)
            && McVersionComparer.CompareVersionGe(minecraftName, "1.1");
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.Forge?.VersionName;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        var loaderError = itemFactory.GetLoaderStatusError(context.ForgeLoader);
        if (loaderError is not null)
            return loaderError;

        var hasVersion = false;
        foreach (var version in GetBaseVersions(context))
        {
            hasVersion = true;
            if (context.Selection.OptiFine is not { } optiFine
                || compatibility.IsOptiFineCompatibleWithForge(optiFine, version))
                return null;
        }

        return Lang.Text(
            hasVersion
                ? "Download.Install.Compat.CompatForgeSpecificOnly"
                : "Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var loader = context.ForgeLoader;
        var (source, count) =
            loader is Loading.LoaderTask<string, List<GameDownload.DlForgeVersionEntry>> task
                ? ((object?)task.output, task.output?.Count ?? -1)
                : (null, -1);
        return (
            context.MinecraftName,
            context.IsInstalling,
            loader?.State ?? LoadState.Waiting,
            source,
            count,
            context.Selection.OptiFine);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var versions = GetFilteredVersions(context);
        if (versions.Count == 0)
            return false;

        if (versions.Count != 1)
        {
            var (recommended, dlForgeVersionEntry) = featuredSelector.Select(versions);
            var fresh = ReferenceEquals(dlForgeVersionEntry, recommended)
                ? null
                : dlForgeVersionEntry;
            if (recommended is not null)
                body.Children.Add(
                    itemFactory.WrapVirtualRow(() => CreateRow(
                        recommended,
                        context,
                        "Download.Version.Type.Recommended")));
            if (fresh is not null)
                body.Children.Add(
                    itemFactory.WrapVirtualRow(() => CreateRow(
                        fresh,
                        context,
                        "Download.Version.Latest.Title")));
            body.Children.Add(itemFactory.CreateAllVersionsLabel(versions.Count));
        }

        foreach (var version in versions)
        {
            var captured = version;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() => CreateRow(captured, context, null)));
        }

        return true;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.Forge = (GameDownload.DlForgeVersionEntry)entry;
        selection.ClearMainOtherThan(InstallLoaderKind.Forge, autoFlags);
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.Forge = null;
    }

    private static IEnumerable<GameDownload.DlForgeVersionEntry> GetBaseVersions(
        InstallLoaderCardContext context)
    {
        if (context.ForgeLoader is not { State: LoadState.Finished } loader
            || loader is not Loading.LoaderTask<string, List<GameDownload.DlForgeVersionEntry>> task
            || !string.Equals(task.input, context.MinecraftName, StringComparison.Ordinal))
            return [];

        return (task.output ?? []).Where(static version =>
            version.Category is not ("universal" or "client"));
    }

    private List<GameDownload.DlForgeVersionEntry> GetFilteredVersions(
        InstallLoaderCardContext context)
    {
        var versions = GetBaseVersions(context);
        if (context.Selection.OptiFine is { } optiFine)
            versions = versions.Where(version =>
                compatibility.IsOptiFineCompatibleWithForge(optiFine, version));
        return [.. versions.OrderByDescending(version => version)];
    }

    private MyListItem CreateRow(
        GameDownload.DlForgeVersionEntry entry,
        InstallLoaderCardContext context,
        string? prefixKey)
    {
        return itemFactory.CreateItem(
            entry,
            entry.VersionName,
            () => formatter.FormatInfo(
                entry,
                new LoaderFormatContext(LauncherCommon.ModeDebug, prefixKey)),
            Metadata.LogoRelativePath,
            () => context.SelectEntry(InstallLoaderKind.Forge, entry),
            [
                itemFactory.CreateIconButton(
                    "lucide/save",
                    "Download.Version.SaveAs",
                    () => installerSaver.Save(specProvider.GetInstallerSpec(entry))),
                itemFactory.CreateChangelogButton(() =>
                {
                    if (specProvider.GetChangelogUrl(entry) is { } url)
                        context.OpenWebsite(url);
                })
            ]);
    }
}