using PCL.Core.Utils.OS;

namespace PCL.Core.Updates;

/// <summary>Windows portable 版本的 APIv3 更新目标检测。</summary>
public static class UpdateTargetDetector
{
    public static UpdateTarget DetectCurrent()
    {
        var arch = SystemInfo.IsArm64System ? "arm64" : "x64";

        return new UpdateTarget(
            "windows",
            arch,
            "portable",
            UpdateInstallMode.SingleFile);
    }
}
