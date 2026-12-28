using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 NeoForge 版本条目副文本。</summary>
public sealed class NeoForgeEntryFormatter
    : ILoaderEntryFormatter<GameDownload.DlNeoForgeListEntry>
{
    public string FormatInfo(
        GameDownload.DlNeoForgeListEntry entry,
        LoaderFormatContext context = default)
    {
        var typeText = Lang.Text(
            entry.IsBeta ? "Download.Version.Type.Preview" : "Download.Version.Type.Stable");
        return context.PrefixKey is null ? typeText : $"{Lang.Text(context.PrefixKey)}  |  {typeText}";
    }
}
