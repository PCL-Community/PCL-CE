namespace PCL.Download.Loaders;

/// <summary>加载器安装器另存任务的下载规格，支持静态地址列表或延迟解析地址。</summary>
public sealed record LoaderInstallerSpec(
    string FileName,
    string? FilterKey,
    IReadOnlyList<string>? StaticUrls = null,
    string? ResolveStageKey = null,
    Func<Action<double>, IReadOnlyList<string>>? ResolveUrls = null)
{
    public bool UsesDynamicResolution => ResolveUrls is not null;
}
