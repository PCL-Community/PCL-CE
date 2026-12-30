using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;
using PCL.Download.Loaders;
using PCL.Install.Selection;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 NeoForge 加载器卡片模块。</summary>
internal sealed class NeoForgeCardModule(
    ILoaderCompatibilityEvaluator compatibility,
    ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlNeoForgeListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlNeoForgeListEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.NeoForge,
        2,
        "Common.Installation.NeoForge",
        "Blocks/NeoForge.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return GameDownload.DlNeoForgeListLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        McLoaderVersionPolicy.IsNeoForgeApplicable(minecraftName);

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.NeoForge?.VersionName;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.OptiFine is not null
            && context.Selection.OptiFine.RequiredNeoForgeVersion is null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithOptiFine");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlNeoForgeListLoader);
        if (loaderError is not null)
            return loaderError;

        return GetVersions(context).Any()
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlNeoForgeListLoader.output.Value;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlNeoForgeListLoader.State,
            (object?)source,
            source?.Count ?? -1,
            context.Selection.OptiFine);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var versions = GetVersions(context).OrderByDescending(version => version).ToList();
        if (versions.Count == 0)
            return false;

        if (versions.Count != 1)
        {
            var featured = featuredSelector.Select(versions);
            if (featured.Primary is { } stable)
                body.Children.Add(
                    itemFactory.WrapVirtualRow(() => CreateRow(
                        stable,
                        context,
                        "Download.Version.Fresh.Latest")));
            if (featured.Secondary is { } beta)
                body.Children.Add(
                    itemFactory.WrapVirtualRow(() => CreateRow(
                        beta,
                        context,
                        "Download.Version.Fresh.Latest")));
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
        selection.NeoForge = (GameDownload.DlNeoForgeListEntry)entry;
        selection.ClearMainOtherThan(InstallLoaderKind.NeoForge, autoFlags);
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.NeoForge = null;
    }

    private IEnumerable<GameDownload.DlNeoForgeListEntry> GetVersions(
        InstallLoaderCardContext context)
    {
        var versions = (GameDownload.DlNeoForgeListLoader.output.Value ?? [])
            .Where(version => version.Inherit == context.MinecraftName);
        if (context.Selection.OptiFine is { } optiFine)
            versions = versions.Where(version =>
                compatibility.IsOptiFineCompatibleWithNeoForge(optiFine, version));
        return versions;
    }

    private MyListItem CreateRow(
        GameDownload.DlNeoForgeListEntry entry,
        InstallLoaderCardContext context,
        string? prefixKey)
    {
        return itemFactory.CreateItem(
            entry,
            entry.VersionName,
            () => formatter.FormatInfo(entry, new LoaderFormatContext(PrefixKey: prefixKey)),
            Metadata.LogoRelativePath,
            () => context.SelectEntry(InstallLoaderKind.NeoForge, entry),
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