using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装选择器中的 Legacy Fabric 加载器卡片模块。</summary>
internal sealed class LegacyFabricCardModule(IInstallLoaderItemFactory itemFactory)
    : IInstallLoaderCardModule
{
    public InstallLoaderCardMetadata Metadata { get; } = new(
        InstallLoaderKind.LegacyFabric,
        4,
        "Common.Installation.LegacyFabric",
        "Blocks/Fabric.png",
        18d,
        new Thickness(0d, 0d, 7d, 0d),
        new Thickness(20d, 40d, 18d, 0d),
        true);

    public Loading.LoaderBase GetListLoader(InstallLoaderCardContext context)
    {
        return GameDownload.DlLegacyFabricListLoader;
    }

    public bool IsApplicable(string minecraftName, InstallLoaderSelection selection) =>
        McLoaderVersionPolicy.IsLegacyFabricApplicable(minecraftName);

    public string? GetSelectedText(InstallLoaderSelection selection, string? minecraftName)
    {
        return selection.LegacyFabricVersion;
    }

    public string? GetError(InstallLoaderCardContext context)
    {
        if (context.Selection.LiteLoader is not null)
            return Lang.Text("Download.Install.Compat.IncompatibleWithLiteLoader");

        var loaderError = itemFactory.GetLoaderStatusError(GameDownload.DlLegacyFabricListLoader);
        if (loaderError is not null)
            return loaderError;

        var gameVersions =
            (GameDownload.DlLegacyFabricListLoader.output.Value?["game"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(version => version["version"]?.ToString() ?? "");
        return gameVersions.Any(version =>
            string.Equals(version, context.MinecraftName, StringComparison.OrdinalIgnoreCase))
            ? null
            : Lang.Text("Download.Install.State.NoVersion");
    }

    public object ComputeBodySignature(InstallLoaderCardContext context)
    {
        var source = GameDownload.DlLegacyFabricListLoader.output.Value;
        var count = (source?["loader"] as JsonArray)?.Count ?? -1;
        return (
            context.MinecraftName,
            context.IsInstalling,
            GameDownload.DlLegacyFabricListLoader.State,
            (object?)source,
            count);
    }

    public bool PopulateBody(StackPanel body, InstallLoaderCardContext context)
    {
        if (GameDownload.DlLegacyFabricListLoader.output.Value?["loader"] is not JsonArray loaders)
            return false;

        foreach (var entry in loaders)
        {
            if (entry is not JsonObject captured)
                continue;
            body.Children.Add(
                itemFactory.WrapVirtualRow(() =>
                {
                    var version = captured["version"]?.ToString() ?? "";
                    var stable = captured["stable"]?.GetValue<bool>() == true;
                    return itemFactory.CreateItem(
                        captured,
                        version,
                        () => stable
                            ? Lang.Text("Download.Version.Type.Stable")
                            : Lang.Text("Download.Version.Type.Preview"),
                        Metadata.LogoRelativePath,
                        () => context.SelectEntry(InstallLoaderKind.LegacyFabric, captured));
                }));
        }

        return body.Children.Count > 0;
    }

    public void Select(
        object entry,
        InstallLoaderSelection selection,
        InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LegacyFabricVersion = ((JsonObject)entry)["version"]?.ToString();
        selection.ClearMainOtherThan(InstallLoaderKind.LegacyFabric, autoFlags);
        autoFlags.LegacyFabricApiHandled = false;
    }

    public void Clear(InstallLoaderSelection selection, InstallLoaderAutoSelectFlags autoFlags)
    {
        selection.LegacyFabricVersion = null;
        selection.LegacyFabricApi = null;
        autoFlags.LegacyFabricApiHandled = false;
    }
}