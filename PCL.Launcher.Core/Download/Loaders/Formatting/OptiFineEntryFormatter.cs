using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 OptiFine 版本条目副文本。</summary>
public sealed class OptiFineEntryFormatter : ILoaderEntryFormatter<GameDownload.DlOptiFineListEntry>
{
    public string FormatInfo(
        GameDownload.DlOptiFineListEntry entry,
        LoaderFormatContext context = default)
    {
        var parts = new List<string>
        {
            Lang.Text(
                entry.IsPreview
                    ? "Download.Version.Type.Preview"
                    : "Download.Version.Type.Release")
        };
        if (entry.ReleaseTime is { } releaseTime)
            parts.Add(Lang.Text("Download.Version.ReleaseDate", Lang.Date(releaseTime, "d")));

        if (entry.RequiredForgeVersion is null && entry.RequiredNeoForgeVersion is null)
            parts.Add(Lang.Text("Download.Version.Optifine.IncompatibleForge"));
        else if (entry.RequiredNeoForgeVersion is { } neoVersion)
            parts.Add(Lang.Text("Download.Version.Optifine.CompatibleNeoForge", neoVersion));
        else if (!string.IsNullOrEmpty(entry.RequiredForgeVersion))
            parts.Add(Lang.Text("Download.Version.Optifine.CompatibleForge", entry.RequiredForgeVersion));

        return string.Join("  |  ", parts);
    }
}
