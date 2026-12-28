using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Fabric API 附属组件卡片模块。</summary>
internal sealed class FabricApiCardModule(
    ICompFileCompatibilityFilter compFilter,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.FabricApi,
        5,
        "Common.Installation.FabricApi",
        "Blocks/Fabric.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return CompDownloadLoaders.DlFabricApiLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        return selection.FabricVersion is not null;
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.FabricApi is { } file
            ? compFilter.FormatSelectedFabricApi(file, minecraftName)
            : null;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.FabricVersion is null)
            return Lang.Text("Download.Install.Compat.RequiresFabric");

        var loaderError = itemFactory.GetLoaderStatusError(CompDownloadLoaders.DlFabricApiLoader);
        if (loaderError is not null)
            return loaderError;

        return compFilter.HasCompatible(
            CompDownloadLoaders.DlFabricApiLoader.output,
            context.MinecraftName)
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = CompDownloadLoaders.DlFabricApiLoader.output;
        return (
            context.MinecraftName,
            context.IsInstalling,
            CompDownloadLoaders.DlFabricApiLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var files = compFilter.FilterCompatible(
            CompDownloadLoaders.DlFabricApiLoader.output,
            context.MinecraftName);
        foreach (var file in files)
        {
            var captured = file;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() => itemFactory.CreateItem(
                    captured,
                    compFilter.FormatSelectedFabricApi(captured, context.MinecraftName),
                    () => captured.ReleaseDate == default
                        ? captured.StatusDescription
                        : $"{captured.StatusDescription}  |  {Lang.Text("Download.Version.ReleaseDate", Lang.Date(captured.ReleaseDate, "g"))}",
                    Metadata.LogoRelativePath,
                    () => context.SelectEntry(InstallLoaderKind.FabricApi, captured))));
        }

        return files.Count > 0;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.FabricApi = (Comp.CompFile)entry;
        autoFlags.FabricApiHandled = true;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.FabricApi = null;
        autoFlags.FabricApiHandled = true;
    }
}