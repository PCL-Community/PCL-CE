namespace PCL.Download.Loaders;

/// <summary>从 OptiFine 官方广告跳转页提取真实下载路径的底层网络抽象。</summary>
public interface IOptiFineOfficialLinkFetcher
{
    string? FetchDownloadPath(string nameFile);
}
