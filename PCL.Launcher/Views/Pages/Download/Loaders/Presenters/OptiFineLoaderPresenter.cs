using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>OptiFine 版本列表展示策略：按主版本/Drop 动态分组，快照版本置顶，长列表虚拟化。</summary>
internal sealed class OptiFineLoaderPresenter(
    ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlOptiFineListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        foreach (var group in grouper.Group(GameDownload.DlOptiFineListLoader.output.Value))
        {
            var captured = group;
            var card = rowFactory.CreateLazyGroupCard(
                () =>
                {
                    var title = captured.IsSpecial
                        ? Lang.Text("Download.Version.Optifine.Snapshot")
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
        IReadOnlyList<GameDownload.DlOptiFineListEntry> entries)
    {
        target.Children.Clear();
        foreach (var entry in entries)
        {
            var captured = entry;
            target.Children.Add(
                rowFactory.WrapVirtualRow(() => rowFactory.CreateRow(
                    captured.DisplayName ?? string.Empty,
                    () => formatter.FormatInfo(captured),
                    "Blocks/GrassPath.png",
                    () => saver.Save(specProvider.GetInstallerSpec(captured)),
                    [rowFactory.CreateChangelogButton(
                        () => specProvider.GetChangelogUrl(captured))])));
        }
    }
}
