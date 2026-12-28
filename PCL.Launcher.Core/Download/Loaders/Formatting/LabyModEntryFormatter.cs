using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 LabyMod 通道副文本。</summary>
public sealed class LabyModEntryFormatter : ILoaderEntryFormatter<LabyModChannelEntry>
{
    public string FormatInfo(LabyModChannelEntry entry, LoaderFormatContext context = default)
    {
        return Lang.Text(
            entry.IsSnapshot ? "Download.Version.Type.Snapshot" : "Download.Version.Type.Stable");
    }
}
