using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 Forge 版本条目副文本。</summary>
public sealed class ForgeEntryFormatter : ILoaderEntryFormatter<GameDownload.DlForgeVersionEntry>
{
    public string FormatInfo(
        GameDownload.DlForgeVersionEntry entry,
        LoaderFormatContext context = default)
    {
        if (context.PrefixKey is not null)
            return $"{Lang.Text(context.PrefixKey)}  |  {Lang.Text("Download.Version.Type.Stable")}";

        var parts = new List<string>();
        if (entry.ReleaseTime is { } releaseTime)
            parts.Add(Lang.Text("Download.Version.ReleaseDate", Lang.Date(releaseTime, "g")));
        if (context.IncludeDebugInfo)
            parts.Add(Lang.Text("Download.Version.Forge.Type", entry.Category));
        return string.Join("  |  ", parts);
    }
}
