namespace PCL.Install.Selection;

/// <summary>记录附属 API 是否已由用户手动决定或完成自动选择，避免反复覆盖用户清空操作。</summary>
public sealed class InstallLoaderAutoSelectFlags
{
    public bool FabricApiHandled { get; set; }

    public bool LegacyFabricApiHandled { get; set; }

    public bool OptiFabricHandled { get; set; }

    public void Reset()
    {
        FabricApiHandled = false;
        LegacyFabricApiHandled = false;
        OptiFabricHandled = false;
    }

    public void MarkAllHandled()
    {
        FabricApiHandled = true;
        LegacyFabricApiHandled = true;
        OptiFabricHandled = true;
    }
}
