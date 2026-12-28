using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 OptiFabric 附属组件卡片模块。</summary>
internal sealed class OptiFabricCardModule(
    ICompFileCompatibilityFilter compFilter,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.OptiFabric,
        9,
        "Common.Installation.OptiFabric",
        "Blocks/OptiFabric.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 15d),
        false);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return CompDownloadLoaders.DlOptiFabricLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        return selection.FabricVersion is not null && selection.OptiFine is not null;
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.OptiFabric is { } file
            ? compFilter.FormatOptiFabricTitle(file)
            : null;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        var drop = McInstanceInfo.VersionToDrop(context.MinecraftName, true);

        var selectionError =
            (drop, context.Selection.FabricVersion, context.Selection.OptiFine) switch
            {
                (>= 140 and <= 150, _, _)
                    => Lang.Text("Download.Install.Compat.OptiFabricOriginsRequired"),
                (_, null, null)
                    => Lang.Text("Download.Install.Compat.RequiresOptiFineAndFabric"),
                (_, null, _)
                    => Lang.Text("Download.Install.Compat.RequiresFabric"),
                (_, _, null)
                    => Lang.Text("Download.Install.Compat.RequiresOptiFine"),
                _
                    => null
            };

        if (selectionError is not null)
            return selectionError;

        var loaderError = itemFactory.GetLoaderStatusError(CompDownloadLoaders.DlOptiFabricLoader);
        return loaderError
            ?? (compFilter.HasCompatible(
                CompDownloadLoaders.DlOptiFabricLoader.output,
                context.MinecraftName)
                ? null
                : Lang.Text("Download.Install.State.NoVersion"));
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = CompDownloadLoaders.DlOptiFabricLoader.output;
        return (
            context.MinecraftName,
            context.IsInstalling,
            CompDownloadLoaders.DlOptiFabricLoader.State,
            (object?)source,
            source?.Count ?? -1);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        var files = compFilter.FilterCompatible(
            CompDownloadLoaders.DlOptiFabricLoader.output,
            context.MinecraftName);
        foreach (var file in files)
        {
            var captured = file;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() => itemFactory.CreateItem(
                    captured,
                    compFilter.FormatOptiFabricTitle(captured),
                    () => captured.ReleaseDate == default
                        ? captured.StatusDescription
                        : $"{captured.StatusDescription}  |  {Lang.Text("Download.Version.ReleaseDate", Lang.Date(captured.ReleaseDate, "g"))}",
                    Metadata.LogoRelativePath,
                    () => context.SelectEntry(InstallLoaderKind.OptiFabric, captured))));
        }

        return files.Count > 0;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.OptiFabric = (Comp.CompFile)entry;
        autoFlags.OptiFabricHandled = true;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.OptiFabric = null;
        autoFlags.OptiFabricHandled = true;
    }
}