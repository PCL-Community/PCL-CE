namespace PCL.Download.Loaders;

/// <summary>LabyMod 通道条目值对象。</summary>
public sealed record LabyModChannelEntry(
    string Version,
    bool IsSnapshot);
