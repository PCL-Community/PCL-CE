using PCL.Core.IO.Net.Http;

namespace PCL.Download.Loaders;

/// <summary>通过 HTTP 抓取 OptiFine 官方 <c>adloadx</c> 页中的真实 <c>downloadx</c> 相对路径。</summary>
public sealed class OptiFineOfficialLinkFetcher : IOptiFineOfficialLinkFetcher
{
    public string? FetchDownloadPath(string nameFile)
    {
        using var response = HttpRequest
            .Create($"https://optifine.net/adloadx?f={nameFile}")
            .WithHeader("Accept", "text/html")
            .WithHeader("Accept-Language", "en-US,en;q=0.5")
            .WithHeader("X-Requested-With", "XMLHttpRequest")
            .SendAsync()
            .GetAwaiter()
            .GetResult();
        response.EnsureSuccessStatusCode();
        return response.AsString().RegexSeek(@"downloadx\?f=[^""']+");
    }
}
