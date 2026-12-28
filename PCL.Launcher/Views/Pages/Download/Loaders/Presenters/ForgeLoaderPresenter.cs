using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>Forge 版本列表展示策略：按 MC 版本分卡，展开时按需拉取并缓存版本列表。</summary>
internal sealed class ForgeLoaderPresenter(
    ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry> featuredSelector,
    ILoaderEntryFormatter<GameDownload.DlForgeVersionEntry> formatter,
    ILoaderInstallerSpecProvider<GameDownload.DlForgeVersionEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    private static readonly IComparer<string> VersionComparer =
        Comparer<string>.Create(MinecraftVersionComparer.CompareVersion);

    private readonly Dictionary<string, List<GameDownload.DlForgeVersionEntry>> _cache = [];

    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        _cache.Clear();

        var mcVersions = (GameDownload.DlForgeListLoader.output.Value ?? [])
            .OrderByDescending(version => version, VersionComparer);
        foreach (var mcVersion in mcVersions)
        {
            var version = mcVersion;
            MyCard? card = null;
            card = rowFactory.CreateLazyGroupCard(
                () => version.Replace("_p", " P"),
                version,
                (target, ver) => LoadVersions(card!, target, ver));
            contentHost.Children.Add(card);
        }
    }

    private void LoadVersions(MyCard card, StackPanel target, string mcVersion)
    {
        target.Children.Clear();
        if (_cache.TryGetValue(mcVersion, out var cached))
        {
            FillVersionList(card, target, mcVersion, cached);
            return;
        }

        var loading = new MyLoading
        {
            Margin = new Thickness(5d)
        };
        loading.SetLocalizedValue(
            MyLoading.TextProperty,
            "Download.Version.Forge.LoadingList");
        var task = new Loading.LoaderTask<string, List<GameDownload.DlForgeVersionEntry>>(
            $"DlForgeVersion {mcVersion}",
            GameDownload.DlForgeVersionMain);
        loading.State = task;
        loading.Click += (_, _) =>
        {
            if (task.State == LoadState.Failed)
                task.Start(mcVersion, true);
        };
        task.OnStateChangedUi += (_, state, _) =>
        {
            switch (state)
            {
                case LoadState.Finished:
                    target.Children.Remove(loading);
                    var versions = task.output ?? [];
                    _cache[mcVersion] = versions;
                    FillVersionList(card, target, mcVersion, versions);
                    break;
                case LoadState.Failed:
                    // 保持错误态加载环，点击即可重试。
                    break;
                case LoadState.Aborted:
                    target.Children.Remove(loading);
                    break;
            }
        };
        target.Children.Add(loading);
        task.Start(mcVersion);
    }

    private void FillVersionList(
        MyCard card,
        StackPanel target,
        string mcVersion,
        List<GameDownload.DlForgeVersionEntry> entries)
    {
        target.Children.Clear();
        var versions = entries
            .OrderByDescending(entry => entry.version)
            .ToList();

        switch (versions.Count)
        {
            case 0:
            {
                var empty = new TextBlock
                {
                    Margin = new Thickness(6d, 4d, 6d, 8d)
                };
                empty.SetLocalizedValue(
                    TextBlock.TextProperty,
                    "Download.Install.State.NoAvailableVersion");
                target.Children.Add(empty);
                break;
            }
            case 1:
            {
                AddVersionRow(target, versions[0], null);
                break;
            }
            default:
            {
                var featured = featuredSelector.Select(versions);
                if (featured.Primary is not null
                    && !ReferenceEquals(featured.Secondary, featured.Primary))
                    AddVersionRow(target, featured.Primary, "Download.Version.Type.Recommended");
                if (featured.Secondary is not null)
                    AddVersionRow(target, featured.Secondary, "Download.Version.Latest.Title");

                target.Children.Add(rowFactory.CreateAllVersionsLabel(versions.Count));
                foreach (var entry in versions)
                    AddVersionRow(target, entry, null);
                break;
            }
        }

        target.Children.Add(new Border { Height = 18d });
        card.InstallMethod = stack => FillVersionList(
            card,
            stack,
            mcVersion,
            _cache.GetValueOrDefault(mcVersion, []));
    }

    private void AddVersionRow(
        StackPanel target,
        GameDownload.DlForgeVersionEntry entry,
        string? prefixKey)
    {
        target.Children.Add(
            rowFactory.WrapVirtualRow(() => rowFactory.CreateRow(
                entry.VersionName,
                () => formatter.FormatInfo(
                    entry,
                    new LoaderFormatContext(LauncherCommon.ModeDebug, prefixKey)),
                "Blocks/Anvil.png",
                () => saver.Save(specProvider.GetInstallerSpec(entry)),
                [rowFactory.CreateChangelogButton(
                    () => specProvider.GetChangelogUrl(entry))])));
    }
}
