using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>传递给单个 <see cref="IInstallLoaderCardModule" /> 的只读上下文与回调。</summary>
internal sealed class InstallLoaderCardContext(
    Func<string?> getMinecraftName,
    Func<bool> getIsInstalling,
    InstallLoaderSelection selection,
    InstallLoaderAutoSelectFlags autoFlags,
    Func<Loading.LoaderBase?> getForgeLoader,
    Action<InstallLoaderKind, object> selectEntry,
    Action<string> openWebsite)
{
    public string? MinecraftName => getMinecraftName();

    public bool IsInstalling => getIsInstalling();

    public InstallLoaderSelection Selection { get; } = selection;

    public InstallLoaderAutoSelectFlags AutoFlags { get; } = autoFlags;

    public Loading.LoaderBase? ForgeLoader => getForgeLoader();

    public void SelectEntry(InstallLoaderKind kind, object entry) => selectEntry(kind, entry);

    public void OpenWebsite(string url) => openWebsite(url);
}
