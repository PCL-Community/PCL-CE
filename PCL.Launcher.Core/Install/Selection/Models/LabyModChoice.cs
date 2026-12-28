using PCL.Core.App.Localization;

namespace PCL.Install.Selection;

/// <summary>LabyMod 安装可选项。</summary>
public sealed record LabyModChoice(
    string Channel,
    string CommitReference,
    string Version)
{
    public bool IsSnapshot => string.Equals(Channel, "snapshot", StringComparison.Ordinal);

    public string FormatDisplayName() =>
        $"{Version} {Lang.Text(IsSnapshot ? "Download.Version.Type.Snapshot" : "Download.Version.Type.Stable")}";
}
