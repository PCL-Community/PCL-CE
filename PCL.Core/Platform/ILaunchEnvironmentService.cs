using System;
using System.Diagnostics;

namespace PCL.Core.Platform;

/// <summary>为游戏进程准备平台相关的环境变量。</summary>
public interface ILaunchEnvironmentService
{
    /// <summary>当前平台是否通过进程环境变量配置游戏启动。</summary>
    bool IsSupported { get; }

    /// <summary>请求游戏进程使用独立显卡。Linux 通过 PRIME 环境变量配置，其余平台由各自的 GPU 偏好服务处理。</summary>
    void ApplyGpuPreference(
        ProcessStartInfo startInfo,
        bool enabled,
        Action<string> log);

    /// <summary>应用已解析的渲染器选择。</summary>
    void ApplyRenderer(
        ProcessStartInfo startInfo,
        GameRenderer renderer,
        Action<string> log);
}