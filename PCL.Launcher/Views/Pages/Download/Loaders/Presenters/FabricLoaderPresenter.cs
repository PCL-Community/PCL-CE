using System.Text.Json.Nodes;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>Fabric / Legacy Fabric 安装器列表展示策略。</summary>
internal sealed class FabricLoaderPresenter(
    bool isLegacy,
    ILoaderEntryFormatter<FabricInstallerEntry> formatter,
    ILoaderInstallerSpecProvider<FabricInstallerEntry> specProvider,
    ILoaderInstallerSaver saver,
    ILoaderRowFactory rowFactory) : ILoaderListPresenter
{
    public void Populate(StackPanel contentHost, MyCard? flatVersionCard)
    {
        contentHost.Children.Clear();
        var result = isLegacy
            ? GameDownload.DlLegacyFabricListLoader.output.Value
            : GameDownload.DlFabricListLoader.output.Value;
        if (result?["installer"] is not JsonArray installers)
            return;

        if (flatVersionCard is not null)
        {
            var installerCount = installers.Count;
            LocalizedText.Bind(
                flatVersionCard,
                MyCard.TitleProperty,
                () => Lang.Text("Download.Version.VersionListCount", installerCount));
        }

        foreach (var node in installers)
        {
            if (node is not JsonObject obj)
                continue;

            var rawVersion = obj["version"]?.ToString() ?? string.Empty;
            var entry = new FabricInstallerEntry(
                rawVersion,
                obj["url"]?.ToString() ?? string.Empty,
                obj["stable"]?.GetValue<bool>() == true,
                isLegacy);
            var title = isLegacy ? rawVersion : rawVersion.Replace("+build", "");
            var changelogUrl = specProvider.GetChangelogUrl(entry);

            contentHost.Children.Add(
                rowFactory.WrapVirtualRow(() =>
                {
                    IReadOnlyList<MyIconButton>? buttons = string.IsNullOrEmpty(changelogUrl)
                        ? null
                        : [rowFactory.CreateChangelogButton(() => changelogUrl)];
                    return rowFactory.CreateRow(
                        title,
                        () => formatter.FormatInfo(entry),
                        "Blocks/Fabric.png",
                        () => saver.Save(specProvider.GetInstallerSpec(entry)),
                        buttons);
                }));
        }
    }
}
