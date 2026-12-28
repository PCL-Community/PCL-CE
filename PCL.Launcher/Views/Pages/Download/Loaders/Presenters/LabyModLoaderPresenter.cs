using System.Text.Json.Nodes;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>LabyMod 安装器通道列表展示策略。</summary>
internal sealed class LabyModLoaderPresenter(
    ILoaderEntryFormatter<LabyModChannelEntry> formatter,
    ILoaderInstallerSpecProvider<LabyModChannelEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    private static readonly string[] Channels = ["production", "snapshot"];

    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        var value = GameDownload.DlLabyModListLoader.output.Value;
        if (value is null)
            return;

        if (flatVersionCard is not null)
            LocalizedText.Bind(
                flatVersionCard,
                MyCard.TitleProperty,
                () => Lang.Text("Download.Version.VersionListCount", value.Count));

        foreach (var channel in Channels)
        {
            if (value[channel] is not JsonObject channelObject)
                continue;

            var entry = new LabyModChannelEntry(
                channelObject["labyModVersion"]?.ToString() ?? channel,
                channel == "snapshot");
            var buttons = new[]
            {
                rowFactory.CreateIconButton(
                    "lucide/save",
                    "Download.Version.SaveAs",
                    () => saver.Save(specProvider.GetInstallerSpec(entry))),
                rowFactory.CreateChangelogButton(() => specProvider.GetChangelogUrl(entry))
            };
            contentHost.Children.Add(
                rowFactory.CreateRow(
                    () => $"{entry.Version} {formatter.FormatInfo(entry)}",
                    () => formatter.FormatInfo(entry),
                    "Blocks/LabyMod.png",
                    () => saver.Save(specProvider.GetInstallerSpec(entry)),
                    buttons));
        }
    }
}
