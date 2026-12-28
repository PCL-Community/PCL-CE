namespace PCL.Download.Loaders;

/// <summary>列表项副文本格式化上下文。</summary>
public readonly record struct LoaderFormatContext(
    bool IncludeDebugInfo = false,
    string? PrefixKey = null);
