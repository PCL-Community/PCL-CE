using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;
using PCL.Download.Loaders;
using PCL.Install.Selection;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Cleanroom 加载器卡片模块。</summary>
internal sealed class CleanroomCardModule(
    ILoaderEntryFormatter<GameDownload.DlCleanroomListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlCleanroomListEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.Cleanroom,
        1,
        "Common.Installation.Cleanroom",
        "Blocks/Cleanroom.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return GameDownload.DlCleanroomListLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        McLoaderVersionPolicy.IsCleanroomApplicable(minecraftName);

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.Cleanroom?.VersionName;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        if (!McLoaderVersionPolicy.IsCleanroomApplicable(context.MinecraftName))
            return Lang.Text("Download.Install.State.NoVersion");
        if (context.Selection.OptiFine is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithOptiFine");
        if (context.Selection.LiteLoader is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithLiteLoader");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlCleanroomListLoader);
        if (loaderError is not null)
            return loaderError;

        return GameDownload.DlCleanroomListLoader.output.Value?.Any(static version =>
                version.Inherit == "1.12.2")
            == true
                ? null
                : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlCleanroomListLoader.output.Value;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlCleanroomListLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var versions = GetVersions(context.MinecraftName);
        if (versions.Count == 0)
            return false;

        var latest = versions[0];
        body.Children.Add(
            itemFactory.WrapVirtualRow(() => CreateRow(
                latest,
                context,
                "Download.Version.Fresh.Latest")));
        body.Children.Add(itemFactory.CreateAllVersionsLabel(versions.Count));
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
        selection.Cleanroom = (GameDownload.DlCleanroomListEntry)entry;
        selection.ClearMainOtherThan(InstallLoaderKind.Cleanroom, autoFlags);
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.Cleanroom = null;
    }

    private static List<GameDownload.DlCleanroomListEntry> GetVersions(string? minecraftName)
    {
        if (!McLoaderVersionPolicy.IsCleanroomApplicable(minecraftName))
            return [];
        return
        [
            .. (GameDownload.DlCleanroomListLoader.output.Value ?? [])
            .Where(version => version.Inherit == "1.12.2")
            .OrderByDescending(version => version)
        ];
    }

    private MyListItem CreateRow(
        GameDownload.DlCleanroomListEntry entry,
        InstallLoaderCardContext context,
        string? prefixKey)
    {
        return itemFactory.CreateItem(
            entry,
            entry.VersionName,
            () => formatter.FormatInfo(entry, new LoaderFormatContext(PrefixKey: prefixKey)),
            Metadata.LogoRelativePath,
            () => context.SelectEntry(InstallLoaderKind.Cleanroom, entry),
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