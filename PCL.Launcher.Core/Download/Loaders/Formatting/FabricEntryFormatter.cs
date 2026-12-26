using PCL.Core.App.Localization;

namespace PCL.Download.Loaders;

/// <summary>格式化 Fabric / Legacy Fabric 版本条目副文本。</summary>
public sealed class FabricEntryFormatter : ILoaderEntryFormatter<FabricInstallerEntry>
{
    public string FormatInfo(FabricInstallerEntry entry, LoaderFormatContext context = default)
    {
        return Lang.Text(
            entry.IsStable ? "Download.Version.Type.Stable" : "Download.Version.Type.Preview");
    }
}
