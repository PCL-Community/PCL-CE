using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 LabyMod 加载器卡片模块。</summary>
internal sealed class LabyModCardModule(
    ILoaderInstallerSpecProvider<LabyModChannelEntry> specProvider,
    ILoaderInstallerSaver installerSaver,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    private static readonly string[] Channels = ["production", "snapshot"];

    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.LabyMod,
        7,
        "Common.Installation.LabyMod",
        "Blocks/LabyMod.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 0d),
        true);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context) =>
        GameDownload.DlLabyModListLoader;

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        MinecraftInstanceInfo.IsFormatFit(minecraftName)
        && MinecraftVersionComparer.CompareVersionGe(minecraftName, "1.8.9");

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName) =>
        selection.LabyModVersion is { } version
            ? $"{version} {(selection.LabyModChannel == "snapshot"
                ? Lang.Text("Download.Version.Type.Snapshot")
                : Lang.Text("Download.Version.Type.Production"))}"
            : null;

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.OptiFine is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithOptiFine");
        if (context.Selection.LiteLoader is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithLiteLoader");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlLabyModListLoader);
        if (loaderError is not null)
            return loaderError;

        return GetChoices(context.MinecraftName).Count > 0
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlLabyModListLoader.output.Value;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlLabyModListLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        foreach (var choice in GetChoices(context.MinecraftName))
        {
            var captured = choice;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() =>
                {
                    var channelEntry = new LabyModChannelEntry(
                        captured.Version,
                        captured.IsSnapshot);
                    return itemFactory.CreateItem(
                        captured,
                        captured.FormatDisplayName,
                        () => captured.IsSnapshot
                            ? Lang.Text("Download.Version.Type.Snapshot")
                            : Lang.Text("Download.Version.Type.Stable"),
                        Metadata.LogoRelativePath,
                        () => context.SelectEntry(InstallLoaderKind.LabyMod, captured),
                        [
                            itemFactory.CreateIconButton(
                                "lucide/save",
                                "Download.Version.SaveAs",
                                () => installerSaver.Save(
                                    specProvider.GetInstallerSpec(channelEntry))),
                            itemFactory.CreateChangelogButton(() =>
                            {
                                if (specProvider.GetChangelogUrl(channelEntry) is { } url)
                                    context.OpenWebsite(url);
                            })
                        ]);
                }));
        }

        return body.Children.Count > 0;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        var choice = (LabyModChoice)entry;
        selection.LabyModChannel = choice.Channel;
        selection.LabyModCommitRef = choice.CommitReference;
        selection.LabyModVersion = choice.Version;
        selection.ClearMainOtherThan(InstallLoaderKind.LabyMod, autoFlags);
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LabyModChannel = null;
        selection.LabyModCommitRef = null;
        selection.LabyModVersion = null;
    }

    private static List<LabyModChoice> GetChoices(string? minecraftName)
    {
        var result = new List<LabyModChoice>();
        var value = GameDownload.DlLabyModListLoader.output.Value;
        if (value is null || string.IsNullOrEmpty(minecraftName))
            return result;

        foreach (var channel in Channels)
        {
            if (value[channel] is not JsonObject channelNode
                || channelNode["minecraftVersions"] is not JsonArray minecraftVersions
                || !minecraftVersions
                    .OfType<JsonObject>()
                    .Any(version => string.Equals(
                        version["version"]?.ToString(),
                        minecraftName,
                        StringComparison.OrdinalIgnoreCase)))
                continue;

            result.Add(
                new LabyModChoice(
                    channel,
                    channelNode["commitReference"]?.ToString() ?? "",
                    channelNode["labyModVersion"]?.ToString() ?? ""));
        }

        return result;
    }
}
