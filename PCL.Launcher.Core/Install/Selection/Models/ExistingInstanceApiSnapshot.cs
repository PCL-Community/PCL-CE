namespace PCL.Install.Selection;

/// <summary>现有实例中扫描到的本地附属 API 文件与远端条目匹配快照。</summary>
public sealed class ExistingInstanceApiSnapshot
{
    public LocalComp.LocalCompFile? FabricApiLocal { get; init; }

    public LocalComp.LocalCompFile? LegacyFabricApiLocal { get; init; }

    public LocalComp.LocalCompFile? OptiFabricLocal { get; init; }

    public string? FabricApiPath => FabricApiLocal?.path;

    public string? LegacyFabricApiPath => LegacyFabricApiLocal?.path;

    public string? OptiFabricPath => OptiFabricLocal?.path;

    public Comp.CompFile? FabricApiMatched { get; set; }

    public Comp.CompFile? LegacyFabricApiMatched { get; set; }

    public Comp.CompFile? OptiFabricMatched { get; set; }
}
