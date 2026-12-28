using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 LiteLoader 版本条目副文本。</summary>
public sealed class LiteLoaderEntryFormatter
    : ILoaderEntryFormatter<GameDownload.DlLiteLoaderListEntry>
{
    public string FormatInfo(
        GameDownload.DlLiteLoaderListEntry entry,
        LoaderFormatContext context = default)
    {
        var parts = new List<string>
        {
            Lang.Text(
                entry.IsPreview
                    ? "Download.Version.Type.Preview"
                    : "Download.Version.Type.Stable")
        };
        if (entry.ReleaseTime is { } releaseTime)
            parts.Add(Lang.Text("Download.Version.ReleaseDate", Lang.Date(releaseTime, "g")));
        return string.Join("  |  ", parts);
    }
}
