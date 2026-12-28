using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 Cleanroom 版本条目副文本。</summary>
public sealed class CleanroomEntryFormatter
    : ILoaderEntryFormatter<GameDownload.DlCleanroomListEntry>
{
    public string FormatInfo(
        GameDownload.DlCleanroomListEntry entry,
        LoaderFormatContext context = default)
    {
        var typeText = Lang.Text(
            entry.IsBeta ? "Download.Version.Type.Preview" : "Download.Version.Type.Stable");
        return context.PrefixKey is null ? typeText : $"{Lang.Text(context.PrefixKey)}  |  {typeText}";
    }
}
