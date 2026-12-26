using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>LiteLoader 版本列表展示策略：按主版本动态分组，未知版本置底，长列表虚拟化。</summary>
internal sealed class LiteLoaderPresenter(
    ILoaderVersionGrouper<GameDownload.DlLiteLoaderListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlLiteLoaderListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlLiteLoaderListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        foreach (var group in grouper.Group(GameDownload.DlLiteLoaderListLoader.output.Value))
        {
            var captured = group;
            var card = rowFactory.CreateLazyGroupCard(
                () =>
                {
                    var title = captured.IsSpecial
                        ? Lang.Text("Minecraft.Version.Unknown")
                        : captured.Key;
                    return $"{title} ({captured.Entries.Count})";
                },
                captured.Entries,
                PopulateGroupRows);
            contentHost.Children.Add(card);
        }
    }

    private void PopulateGroupRows(
        StackPanel target,
        IReadOnlyList<GameDownload.DlLiteLoaderListEntry> entries)
    {
        target.Children.Clear();
        foreach (var entry in entries)
        {
            var captured = entry;
            var versionsUrl = specProvider.GetChangelogUrl(captured);
            target.Children.Add(
                rowFactory.WrapVirtualRow(() =>
                {
                    IReadOnlyList<MyIconButton> buttons = string.IsNullOrEmpty(versionsUrl)
                        ? []
                        :
                        [
                            rowFactory.CreateIconButton(
                                "lucide/list",
                                "Download.Version.ViewAllVersions",
                                () => LauncherUi.Interaction?.OpenWebsite(versionsUrl))
                        ];
                    return rowFactory.CreateRow(
                        captured.Inherit ?? string.Empty,
                        () => formatter.FormatInfo(captured),
                        "Blocks/Egg.png",
                        () => saver.Save(specProvider.GetInstallerSpec(captured)),
                        buttons);
                }));
        }
    }
}
