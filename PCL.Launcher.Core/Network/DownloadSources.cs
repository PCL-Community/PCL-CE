using System.Globalization;
using PCL.Core.IO;

namespace PCL;

/// <summary>下载源排序与镜像地址生成，供业务模块共享。</summary>
public static class DownloadSources
{
    internal const int MirrorZMaxAttempts = 10;

    private const string MirrorZHost = "mirrors.cernet.edu.cn";

    private static readonly string[] BmclapiHosts = ["bmclapi2.bangbang93.com", "bmclapi.bangbang93.com"];

    private static readonly string[] MirrorZStrippedPrefixes = ["/maven", "/libraries"];

    /// <summary>下载文件时是否优先使用官方源。</summary>
    public static bool PreferMojang { get; set; }

    internal static bool IsBmclapi(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && BmclapiHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
    }

    internal static bool IsMirrorZ(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && uri.Host.Equals(MirrorZHost, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? MirrorZUrlGet(string url, int nth)
    {
        if (nth < 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !BmclapiHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            return null;

        var path = uri.AbsolutePath;
        var prefix = MirrorZStrippedPrefixes.FirstOrDefault(
            p => path.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
        if (prefix is not null) path = path[prefix.Length..];

        var query = string.Join('&', uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair => !pair.StartsWith("nth=", StringComparison.OrdinalIgnoreCase))
            .Append($"nth={nth.ToString(CultureInfo.InvariantCulture)}"));
        return $"https://{MirrorZHost}/bmclapi{path}?{query}";
    }

    public static IEnumerable<string> Order(
        IEnumerable<string> officialUrls,
        IEnumerable<string> mirrorUrls)
    {
        return PreferMojang
            ? officialUrls.Union(mirrorUrls)
            : mirrorUrls.Union(officialUrls);
    }

    /// <summary>读取 Forge 推荐版本缓存。</summary>
    public static string? ForgeRecommendedGet(string? mcInstance)
    {
        try
        {
            if (mcInstance is null)
                return null;
            var list = Files.ReadAllTextOrEmpty(
                Path.Combine(LauncherPaths.Temp, "Cache", "ForgeRecommendedList.json"));
            if (string.IsNullOrEmpty(list))
            {
                LauncherCommon.Log("[Download] 没有 Forge 推荐版本缓存文件");
                return null;
            }

            var json = (JsonObject)LauncherCommon.GetJson(list);
            if (!mcInstance.Contains(".") || !json.ContainsKey(mcInstance))
                return null;
            return (json[mcInstance] ?? "").ToString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>获取 Assets 文件的下载地址列表。</summary>
    public static IEnumerable<string> AssetsGet(string original)
    {
        original = original.Replace(
            "http://resources.download.minecraft.net",
            "https://resources.download.minecraft.net");
        return Order(
            [original],
            [
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com/assets")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com/assets")
                    .Replace(
                        "https://resources.download.minecraft.net",
                        "https://bmclapi2.bangbang93.com/assets")
            ]);
    }
}