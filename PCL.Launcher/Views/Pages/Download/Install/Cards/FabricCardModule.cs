using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Download.Loaders;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Fabric 加载器卡片模块。</summary>
internal sealed class FabricCardModule(
    IGameVersionNormalizer versionNormalizer,
    IInstallLoaderItemFactory itemFactory) : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.Fabric,
        3,
        "Common.Installation.Fabric",
        "Blocks/Fabric.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 0d),
        true);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return GameDownload.DlFabricListLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        var drop = McInstanceInfo.VersionToDrop(minecraftName, true);
        return drop >= 130
            && (drop > 130 || McVersionComparer.CompareVersionGe(minecraftName, "18w43b"));
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.FabricVersion?.Replace("+build", "");
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.OptiFine is not null
            && McVersionComparer.CompareVersionGe(context.MinecraftName ?? "", "1.20.5"))
            return Lang.Text("Download.Install.Compat.IncompatibleWithOptiFine");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlFabricListLoader);
        if (loaderError is not null)
            return loaderError;

        var normalized = versionNormalizer.Normalize(context.MinecraftName ?? "");
        var gameVersions =
            (GameDownload.DlFabricListLoader.output.Value?["game"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(version => version["version"]?.ToString() ?? "");
        return gameVersions.Any(version =>
            string.Equals(version, normalized, StringComparison.OrdinalIgnoreCase))
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlFabricListLoader.output.Value;
        var count = (source?["loader"] as JsonArray)?.Count ?? -1;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlFabricListLoader.State,
            (object?)source,
            count);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        if (GameDownload.DlFabricListLoader.output.Value?["loader"] is not JsonArray loaders)
            return false;

        var versions = loaders.OfType<JsonObject>().ToList();
        if (versions.Count == 0)
            return false;

        body.Children.Add(
            itemFactory.CreateVersionList(
                versions,
                entry => (entry["version"]?.ToString() ?? "").Replace("+build", ""),
                entry => entry["stable"]?.GetValue<bool>() == true
                    ? Lang.Text("Download.Version.Type.Stable")
                    : Lang.Text("Download.Version.Type.Preview"),
                Metadata.LogoRelativePath,
                entry => context.SelectEntry(InstallLoaderKind.Fabric, entry),
                () => context.OpenWebsite(FabricInstallerSpecProvider.ChangelogUrl)));
        return true;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.FabricVersion = ((JsonObject)entry)["version"]?.ToString();
        selection.ClearMainOtherThan(InstallLoaderKind.Fabric, autoFlags);
        autoFlags.FabricApiHandled = false;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.FabricVersion = null;
        selection.FabricApi = null;
        selection.OptiFabric = null;
        autoFlags.FabricApiHandled = false;
        autoFlags.OptiFabricHandled = false;
    }
}