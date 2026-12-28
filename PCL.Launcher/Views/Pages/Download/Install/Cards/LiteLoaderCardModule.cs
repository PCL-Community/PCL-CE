using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 LiteLoader 卡片模块。</summary>
internal sealed class LiteLoaderCardModule(
    ILoaderEntryFormatter<GameDownload.DlLiteLoaderListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlLiteLoaderListEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.LiteLoader,
        10,
        "Common.Installation.LiteLoader",
        "Blocks/Egg.png",
        20d,
        new Thickness(-1d, 0d, 6d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context) =>
        GameDownload.DlLiteLoaderListLoader;

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        MinecraftInstanceInfo.IsFormatFit(minecraftName)
        && MinecraftVersionComparer.CompareVersionGe(minecraftName, "1.5.2")
        && MinecraftVersionComparer.CompareVersionGe("1.12.2", minecraftName);

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName) =>
        selection.LiteLoader?.Inherit;

    public string? GetError(InstallLoaderCardContext context)
    {
        var selection = context.Selection;
        if (selection.NeoForge is not null
            || selection.LegacyFabricVersion is not null
            || selection.LabyModCommitRef is not null
            || selection.Cleanroom is not null)
            return Lang.Text(
                "Download.Install.Compat.IncompatibleWithLoader",
                selection.NeoForge is not null
                    ? "NeoForge"
                    : selection.LegacyFabricVersion is not null
                        ? "Legacy Fabric"
                        : selection.LabyModCommitRef is not null
                            ? "LabyMod"
                            : "Cleanroom");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlLiteLoaderListLoader);
        if (loaderError is not null)
            return loaderError;

        return GetVersions(context.MinecraftName).Count > 0
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlLiteLoaderListLoader.output.Value;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlLiteLoaderListLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var versions = GetVersions(context.MinecraftName);
        if (versions.Count == 0)
            return false;

        foreach (var version in versions)
        {
            var captured = version;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() =>
                {
                    var saveButton = itemFactory.CreateIconButton(
                        "lucide/save",
                        "Download.Version.SaveInstaller",
                        () => installerSaver.Save(specProvider.GetInstallerSpec(captured)));
                    var versionsUrl = specProvider.GetChangelogUrl(captured);
                    IReadOnlyList<UI.Controls.MyIconButton> buttons =
                        string.IsNullOrEmpty(versionsUrl)
                            ? [saveButton]
                            :
                            [
                                saveButton,
                                itemFactory.CreateIconButton(
                                    "lucide/list",
                                    "Download.Version.ViewAllVersions",
                                    () => context.OpenWebsite(versionsUrl))
                            ];
                    return itemFactory.CreateItem(
                        captured,
                        captured.Inherit ?? "",
                        () => formatter.FormatInfo(captured),
                        Metadata.LogoRelativePath,
                        () => context.SelectEntry(InstallLoaderKind.LiteLoader, captured),
                        buttons);
                }));
        }

        return true;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LiteLoader = (GameDownload.DlLiteLoaderListEntry)entry;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LiteLoader = null;
    }

    private static List<GameDownload.DlLiteLoaderListEntry> GetVersions(string? minecraftName)
    {
        return
        [
            .. (GameDownload.DlLiteLoaderListLoader.output.Value ?? [])
                .Where(version => string.Equals(
                    version.Inherit,
                    minecraftName,
                    StringComparison.Ordinal))
        ];
    }
}
