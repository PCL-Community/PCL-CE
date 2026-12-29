using System.Reflection;
using Avalonia.Platform;
using PCL.Core.Platform;

namespace PCL.Core.UI;

/// <summary>基于界面框架资源加载器（<c>avares://</c>）的打包资源访问实现。</summary>
public sealed class ResourceStore : IResourceStore
{
    /// <summary>入口程序集资源清单名的固定前缀，与入口 csproj 的 LogicalName 约定一致。</summary>
    private const string ManifestRoot = "PCL.";

    private const string AssetRoot = "Assets/";

    private static readonly Assembly? EntryAssembly = Assembly.GetEntryAssembly();
    private static readonly string? EntryAssemblyName = EntryAssembly?.GetName().Name;

    private static readonly string ImageRootUri =
        $"avares://{EntryAssemblyName ?? "PCL.Launcher"}/{AssetRoot}Images/";

    public string GetImageRootUri()
    {
        return ImageRootUri;
    }

    public Stream? GetResourceStream(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (EntryAssembly is null || string.IsNullOrEmpty(EntryAssemblyName)) return null;

        var normalized = path.Replace('\\', '/').TrimStart('/');

        // 入口程序集按 <ManifestRoot><相对路径> 的清单名打包启动链资源（见 PCL.Launcher.csproj）
        var candidate = ManifestRoot + normalized.Replace('/', '.');
        if (EntryAssembly.GetManifestResourceStream(candidate) is { } stream)
            return stream;

        if (TryOpenAvares(EntryAssemblyName, normalized) is { } direct)
            return direct;
        if (!normalized.StartsWith(AssetRoot, StringComparison.OrdinalIgnoreCase)
            && TryOpenAvares(EntryAssemblyName, AssetRoot + normalized) is { } asset)
            return asset;

        return null;
    }

    private static Stream? TryOpenAvares(string assemblyName, string path)
    {
        try
        {
            var uri = new Uri($"avares://{assemblyName}/{path}");
            return AssetLoader.Exists(uri) ? AssetLoader.Open(uri) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}