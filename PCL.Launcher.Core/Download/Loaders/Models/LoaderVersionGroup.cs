namespace PCL.Download.Loaders;

/// <summary>按 Minecraft 主版本或特殊类别分组后的加载器版本集合。</summary>
public sealed record LoaderVersionGroup<TEntry>(
    string Key,
    bool IsSpecial,
    IReadOnlyList<TEntry> Entries);
