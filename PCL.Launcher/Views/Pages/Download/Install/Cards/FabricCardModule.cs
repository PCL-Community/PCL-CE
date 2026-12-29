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

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context) =>
        GameDownload.DlFabricListLoader;

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection)
    {
        var drop = MinecraftInstanceInfo.VersionToDrop(minecraftName, true);
        return drop >= 130
            && (drop > 130 || MinecraftVersionComparer.CompareVersionGe(minecraftName, "18w43b"));
    }

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName) =>
        selection.FabricVersion?.Replace("+build", "");

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.OptiFine is not null
            && MinecraftVersionComparer.CompareVersionGe(context.MinecraftName ?? "", "1.20.5"))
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
        var loaders = (GameDownload.DlFabricListLoader.output.Value?["loader"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .ToList();
        foreach (var entry in loaders)
        {
            var captured = entry;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() =>
                {
                    var version = (captured["version"]?.ToString() ?? "").Replace("+build", "");
                    var stable = captured["stable"]?.GetValue<bool>() == true;
                    return itemFactory.CreateItem(
                        captured,
                        version,
                        () => stable
                            ? Lang.Text("Download.Version.Type.Stable")
                            : Lang.Text("Download.Version.Type.Preview"),
                        Metadata.LogoRelativePath,
                        () => context.SelectEntry(InstallLoaderKind.Fabric, captured),
                        [
                            itemFactory.CreateChangelogButton(
                                () => context.OpenWebsite(FabricInstallerSpecProvider.ChangelogUrl))
                        ]);
                }));
        }

        return body.Children.Count > 0;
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
