using System.Runtime.CompilerServices;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Utils;
using PCL.Network;

namespace PCL;

public static partial class GameDownload
{
    private static readonly ConditionalWeakTable<Loading.LoaderTask, Lock> SourceGates = new();
    private static readonly string[] SourceArray = ["minecraftforge", "fabricmc", "neoforged"];

    /// <summary>
    ///     下载文件（而非获取版本列表）的时候，是否优先使用官方源。
    /// </summary>
    public static bool DlSourcePreferMojang =>
        Config.Download.FileSource == 2
        || (Config.Download.FileSource == 1 && DownloadSources.PreferMojang);

    /// <summary>
    ///     获取版本列表（而非下载文件）的时候，是否优先使用官方源。
    /// </summary>
    public static bool DlVersionListPreferMojang =>
        Config.Download.VersionListSource == 2
        || (Config.Download.VersionListSource == 1 && DownloadSources.PreferMojang);

    /// <summary>
    ///     对可能涉及 Mod 镜像源的请求进行处理，返回字符串或 JSON 对象。
    /// </summary>
    public static T DlModRequest<T>(string url)
    {
        return DlModRequestAsync<T>(url).GetAwaiter().GetResult();
    }

    /// <summary>对可能涉及 Mod 镜像源的请求进行处理，返回字符串或 JSON 对象。</summary>
    public static Task<T> DlModRequestAsync<T>(string url)
    {
        return DlModRequestAsync<T>(url, CancellationToken.None);
    }

    internal static Task<T> DlModRequestAsync<T>(string url, CancellationToken cancellationToken)
    {
        return RequestModAsync<T>(
            DlModSourceUrls(url, true),
            (source, timeout) => Requester.FetchAsync<T>(
                source,
                new RequestParam
                {
                    Timeout = timeout * 1000,
                    UseBrowserUserAgent = true
                },
                cancellationToken),
            cancellationToken);
    }

    /// <summary>
    ///     非泛型版本的 DlModRequest，返回 string
    /// </summary>
    public static string DlModRequest(
        string url,
        string method,
        string data,
        string contentType,
        bool allowMirror = false)
    {
        return DlModRequest<string>(url, method, data, contentType, allowMirror);
    }

    /// <summary>
    ///     对可能涉及 Mod 镜像源的请求进行处理。
    /// </summary>
    public static T DlModRequest<T>(
        string url,
        string method,
        string data,
        string contentType,
        bool allowMirror = false)
    {
        return DlModRequestAsync<T>(url, method, data, contentType, allowMirror)
            .GetAwaiter()
            .GetResult();
    }

    /// <summary>对可能涉及 Mod 镜像源的请求进行处理。</summary>
    public static Task<T> DlModRequestAsync<T>(
        string url,
        string method,
        string data,
        string contentType,
        bool allowMirror = false)
    {
        return RequestModAsync<T>(
            DlModSourceUrls(url, allowMirror),
            (source, timeout) => Requester.FetchAsync<T>(
                source,
                new FetchParam
                {
                    Method = method,
                    Content = data,
                    ContentType = contentType,
                    Timeout = timeout * 1000
                },
                3,
                CancellationToken.None));
    }

    internal static async Task<T> RequestModAsync<T>(
        List<(string Url, int Timeout)> urls,
        Func<string, int, Task<T>> fetch,
        CancellationToken cancellationToken = default)
    {
        var exs = "";
        foreach (var (source, timeout) in urls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await fetch(source, timeout).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ex.Message.ContainsF("mcimirror")) exs += $"{ex.Message}\r\n";
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw new Exception(exs);
    }

    /// <summary>按镜像源设置生成 Mod 请求的源与超时顺序。</summary>
    private static List<(string Url, int Timeout)> DlModSourceUrls(string url, bool allowMirror)
    {
        var urls = new List<(string Url, int Timeout)>();
        var mcimUrl = DlSourceModGet(url);
        if (mcimUrl is null || mcimUrl == url) return urls;

        switch (allowMirror ? Config.Download.Comp.CompSourceSolution : 2)
        {
            case 0:
                urls.Add((mcimUrl, 5));
                urls.Add((mcimUrl, 10));
                urls.Add((url, 15));
                break;
            case 1:
                urls.Add((url, 5));
                urls.Add((mcimUrl, 5));
                urls.Add((url, 15));
                urls.Add((mcimUrl, 10));
                break;
            default:
                urls.Add((url, 5));
                urls.Add((url, 15));
                urls.Add((mcimUrl, 10));
                break;
        }

        return urls;
    }

    /// <summary>
    ///     下载文件（而非获取版本列表）的时候，根据是否优先使用官方源决定使用 Url 的顺序。
    /// </summary>
    public static IEnumerable<string> DlSourceOrder(
        IEnumerable<string> officialUrls,
        IEnumerable<string> mirrorUrls)
    {
        return DownloadSources.Order(officialUrls, mirrorUrls);
    }

    /// <summary>
    ///     获取版本列表（而非下载文件）的时候，根据是否优先使用官方源决定使用 Url 的顺序。
    /// </summary>
    public static IEnumerable<string> DlVersionListOrder(
        IEnumerable<string> officialUrls,
        IEnumerable<string> mirrorUrls)
    {
        return DlVersionListPreferMojang
            ? officialUrls.Union(mirrorUrls)
            : mirrorUrls.Union(officialUrls);
    }

    /// <summary>
    ///     下载 Assets 文件。
    /// </summary>
    public static IEnumerable<string> DlSourceAssetsGet(string original)
    {
        original = original
            .Replace(
                "http://resources.download.minecraft.net",
                "https://resources.download.minecraft.net");
        return DlSourceOrder(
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

    /// <summary>
    ///     下载 Libraries 文件。
    /// </summary>
    public static IEnumerable<string> DlSourceLibraryGet(string original)
    {
        if (SourceArray.Any(original.Contains))
            return
            [
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://libraries.minecraft.net",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://zkitefly.github.io/unlisted-versions-of-minecraft",
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto"),
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://libraries.minecraft.net",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://zkitefly.github.io/unlisted-versions-of-minecraft",
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto")
            ];

        return DlSourceOrder(
            [original],
            [
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://libraries.minecraft.net",
                        "https://bmclapi2.bangbang93.com/maven")
                    .Replace(
                        "https://zkitefly.github.io/unlisted-versions-of-minecraft",
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto"),
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://libraries.minecraft.net",
                        "https://bmclapi2.bangbang93.com/libraries")
                    .Replace(
                        "https://zkitefly.github.io/unlisted-versions-of-minecraft",
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto"),
                original
            ]);
    }

    /// <summary>
    ///     下载 Launcher 或 Meta 文件。
    ///     不应使用它来获取版本列表（因为它只使用文件下载源设置来决定源顺序）。
    /// </summary>
    public static IEnumerable<string> DlSourceLauncherOrMetaGet(string original)
    {
        if (original is null)
            throw new Exception(Lang.Text("Minecraft.Download.Error.NoJsonDownloadAddress"));
        return DlSourceOrder(
            [original],
            [
                original
                    .Replace(
                        "https://piston-data.mojang.com",
                        "https://bmclapi2.bangbang93.com")
                    .Replace(
                        "https://piston-meta.mojang.com",
                        "https://bmclapi2.bangbang93.com")
                    .Replace(
                        "https://launcher.mojang.com",
                        "https://bmclapi2.bangbang93.com")
                    .Replace(
                        "https://launchermeta.mojang.com",
                        "https://bmclapi2.bangbang93.com")
                    .Replace(
                        "https://zkitefly.github.io/unlisted-versions-of-minecraft",
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto"),
                original
            ]);
    }

    /// <summary>
    ///     Mod Api 镜像源
    /// </summary>
    /// <param name="original"></param>
    /// <returns></returns>
    public static string DlSourceModGet(string original)
    {
        return original
            .Replace(
                "https://api.modrinth.com",
                "https://mod.mcimirror.top/modrinth")
            .Replace(
                "https://api.curseforge.com",
                "https://mod.mcimirror.top/curseforge");
    }

    /// <summary>
    ///     Mod 下载镜像源
    /// </summary>
    /// <param name="original"></param>
    /// <returns></returns>
    public static List<string> DlSourceModDownloadGet(string original)
    {
        var res = new List<string>();
        var mirrorDl = original
            .Replace(
                "https://cdn.modrinth.com",
                "https://mod.mcimirror.top")
            .Replace(
                "https://edge.forgecdn.net",
                "https://mod.mcimirror.top");
        switch (Config.Download.Comp.CompSourceSolution)
        {
            case 0:
            {
                res.Add(mirrorDl);
                res.Add(mirrorDl);
                break;
            }
            case 1:
            {
                res.Add(original);
                res.Add(mirrorDl);
                break;
            }
            case 2:
            {
                res.Add(original);
                res.Add(original);
                break;
            }

            default:
            {
                Config.Download.Comp.CompSourceSolution = 1;
                res.Add(original);
                break;
            }
        }

        res.Add(original);
        return res;
    }

    internal static void DlSourceLoader<InputType, OutputType>(
        Loading.LoaderTask<InputType, OutputType> mainLoader,
        List<KeyValuePair<Loading.LoaderTask<InputType, OutputType>, int>> loaderList,
        bool isForceRestart = false)
    {
        lock (SourceGates.GetOrCreateValue(mainLoader))
        {
            var token = mainLoader.AbortedToken;
            var input = mainLoader.input;
            if (mainLoader.IsAborted) throw new ThreadInterruptedException();

            if (!isForceRestart)
                foreach (var (source, _) in loaderList)
                    if (source.State == LoadState.Finished
                        && EqualityComparer<InputType?>.Default.Equals(source.input, input))
                    {
                        mainLoader.output = source.output;
                        return;
                    }

            var started = 0;
            var previousLimit = 0;
            var pending = new List<Task>(loaderList.Count);
            try
            {
                foreach (var (source, limit) in loaderList)
                {
                    token.ThrowIfCancellationRequested();
                    source.Start(input, isForceRestart);
                    started++;
                    var deadline = Environment.TickCount64 + (limit - previousLimit) * 1000L;
                    previousLimit = limit;
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        pending.Clear();
                        for (var i = 0; i < started; i++)
                        {
                            var active = loaderList[i].Key;
                            var state = active.State;
                            switch (state)
                            {
                                case LoadState.Finished:
                                    mainLoader.output = active.output;
                                    return;
                                case LoadState.Loading
                                    when active.lastRunningTask is { } task:
                                    pending.Add(task);
                                    break;
                            }
                        }

                        var remaining = deadline - Environment.TickCount64;
                        if (pending.Count == 0 || remaining <= 0) break;
                        Task.WaitAny([.. pending], (int)remaining, token);
                    }
                }

                Exception? error = null;
                foreach (var (source, _) in loaderList)
                    if (source.State == LoadState.Failed
                        && (error is null || source.Error is NotFoundException))
                        error = source.Error;
                throw error ?? new TimeoutException(Lang.Text("Minecraft.Download.Error.Timeout"));
            }
            finally
            {
                for (var i = 0; i < started; i++)
                    if (loaderList[i].Key.State == LoadState.Loading)
                        loaderList[i].Key.Abort();
            }
        }
    }
}