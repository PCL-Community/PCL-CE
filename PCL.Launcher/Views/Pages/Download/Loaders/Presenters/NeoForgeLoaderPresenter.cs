using Avalonia.Controls;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>NeoForge 版本列表展示策略：按 MC 版本分卡并置顶最新稳定/测试版。</summary>
internal sealed class NeoForgeLoaderPresenter(
    ILoaderVersionGrouper<GameDownload.DlNeoForgeListEntry> grouper,
    ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlNeoForgeListEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlNeoForgeListEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        foreach (var group in grouper.Group(GameDownload.DlNeoForgeListLoader.output.Value))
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
        IReadOnlyList<GameDownload.DlNeoForgeListEntry> entries)
    {
        target.Children.Clear();
        if (entries.Count == 1)
        {
            AddEntryRow(target, entries[0], null);
            return;
        }

        var featured = featuredSelector.Select(entries);
        if (featured.Primary is not null)
            AddEntryRow(target, featured.Primary, "Download.Version.Fresh.Latest");
        if (featured.Secondary is not null)
            AddEntryRow(target, featured.Secondary, "Download.Version.Fresh.Latest");

        target.Children.Add(rowFactory.CreateAllVersionsLabel(entries.Count));
        foreach (var entry in entries)
            AddEntryRow(target, entry, null);
    }

    private void AddEntryRow(
        StackPanel target,
        GameDownload.DlNeoForgeListEntry entry,
        string? prefixKey)
    {
        target.Children.Add(
            rowFactory.WrapVirtualRow(() => rowFactory.CreateRow(
                entry.VersionName,
                () => formatter.FormatInfo(entry, new LoaderFormatContext(PrefixKey: prefixKey)),
                "Blocks/NeoForge.png",
                () => saver.Save(specProvider.GetInstallerSpec(entry)),
                [rowFactory.CreateChangelogButton(
                    () => specProvider.GetChangelogUrl(entry))])));
    }
}
