namespace PCL.Download.Loaders;

/// <summary>解析 OptiFine 下载地址列表（镜像 + 官方回退）的抽象。</summary>
public interface IOptiFineDownloadUrlResolver
{
    string GetBmclapiUrl(GameDownload.DlOptiFineListEntry entry);

    IReadOnlyList<string> Resolve(
        GameDownload.DlOptiFineListEntry entry,
        Action<double>? reportProgress = null);
}
