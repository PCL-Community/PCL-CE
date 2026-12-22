using PCL.Core.Platform;

namespace PCL.Platform;

/// <summary>当前平台没有按可执行文件写入系统 GPU 偏好的实现。</summary>
public sealed class UnsupportedGpuPreferenceService : IGpuPreferenceService
{
    public bool IsSupported => false;

    public void Set(string javaExecutablePath, bool preferHighPerformance)
    {
    }
}