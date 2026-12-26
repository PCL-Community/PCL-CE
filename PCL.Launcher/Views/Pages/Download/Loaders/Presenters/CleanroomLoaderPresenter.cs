using Avalonia.Controls;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>Cleanroom 版本列表展示策略：按 MC 版本分卡并置顶最新版本。</summary>
internal sealed class CleanroomLoaderPresenter(
    ILoaderVersionGrouper<GameDownload.DlCleanroomListEntry> grouper,
    ILoaderEntryFormatter<GameDownload.DlCleanroomListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlCleanroomListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        foreach (var group in grouper.Group(GameDownload.DlCleanroomListLoader.output.Value))
        {
            var title = $"{group.Key} ({group.Entries.Count})";
            contentHost.Children.Add(
                rowFactory.CreateLazyGroupCard(
                    () => title,
                    group.Entries,
                    PopulateGroupRows));
        }
    }

    private void PopulateGroupRows(
        StackPanel target,
        IReadOnlyList<GameDownload.DlCleanroomListEntry> entries)
    {
        target.Children.Clear();
        if (entries.Count > 0)
            AddEntryRow(target, entries[0], "Download.Version.Fresh.Latest");

        target.Children.Add(rowFactory.CreateAllVersionsLabel(entries.Count));
        foreach (var entry in entries)
            AddEntryRow(target, entry, null);
    }

    private void AddEntryRow(
        StackPanel target,
        GameDownload.DlCleanroomListEntry entry,
        string? prefixKey)
    {
        target.Children.Add(
            rowFactory.WrapVirtualRow(() => rowFactory.CreateRow(
                entry.VersionName,
                () => formatter.FormatInfo(entry, new LoaderFormatContext(PrefixKey: prefixKey)),
                "Blocks/Cleanroom.png",
                () => saver.Save(specProvider.GetInstallerSpec(entry)),
                [rowFactory.CreateChangelogButton(
                    () => specProvider.GetChangelogUrl(entry))])));
    }
}
