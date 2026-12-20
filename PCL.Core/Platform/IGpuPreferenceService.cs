namespace PCL.Core.Platform;

/// <summary>按可执行文件写入系统 GPU 偏好。仅 Windows 通过注册表提供该能力，其他平台由启动环境服务处理。</summary>
public interface IGpuPreferenceService
{
    bool IsSupported { get; }
    void Set(string javaExecutablePath, bool preferHighPerformance);
}