using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Legacy Fabric API 附属组件卡片模块。</summary>
internal sealed class LegacyFabricApiCardModule(
    ICompFileCompatibilityFilter compFilter,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.LegacyFabricApi,
        6,
        "Common.Installation.LegacyFabricApi",
        "Blocks/Fabric.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context) =>
        CompDownloadLoaders.DlLegacyFabricApiLoader;

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        selection.LegacyFabricVersion is not null;

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName) =>
        selection.LegacyFabricApi is { } file
            ? compFilter.FormatLegacyFabricApiTitle(file)
            : null;

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.LegacyFabricVersion is null)
            return Lang.Text("Download.Install.Compat.RequiresLegacyFabric");

        var loaderError =
            itemFactory.GetLoaderStatusError(CompDownloadLoaders.DlLegacyFabricApiLoader);
        if (loaderError is not null)
            return loaderError;

        return compFilter
            .FilterCompatible(
                CompDownloadLoaders.DlLegacyFabricApiLoader.output,
                context.MinecraftName)
            .Count > 0
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = CompDownloadLoaders.DlLegacyFabricApiLoader.output;
        return (
            context.MinecraftName,
            context.IsInstalling,
            CompDownloadLoaders.DlLegacyFabricApiLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var files = compFilter.FilterCompatible(
            CompDownloadLoaders.DlLegacyFabricApiLoader.output,
            context.MinecraftName);
        foreach (var file in files)
        {
            var captured = file;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() => itemFactory.CreateItem(
                    captured,
                    compFilter.FormatLegacyFabricApiTitle(captured),
                    () => captured.ReleaseDate == default
                        ? captured.StatusDescription
                        : $"{captured.StatusDescription}  |  {Lang.Text("Download.Version.ReleaseDate", Lang.Date(captured.ReleaseDate, "g"))}",
                    Metadata.LogoRelativePath,
                    () => context.SelectEntry(InstallLoaderKind.LegacyFabricApi, captured))));
        }

        return files.Count > 0;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LegacyFabricApi = (Comp.CompFile)entry;
        autoFlags.LegacyFabricApiHandled = true;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LegacyFabricApi = null;
        autoFlags.LegacyFabricApiHandled = true;
    }
}
