namespace PCL.Download.Loaders;

/// <summary>为单个加载器条目生成本地化列表副文本的抽象。</summary>
public interface ILoaderEntryFormatter<in TEntry>
{
    string FormatInfo(TEntry entry, LoaderFormatContext context = default);
}
