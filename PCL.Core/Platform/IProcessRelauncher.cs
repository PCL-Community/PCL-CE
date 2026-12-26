using System.Collections.Generic;
using System.Diagnostics;

namespace PCL.Core.Platform;

/// <summary>跨平台重拉起启动器进程接口。</summary>
public interface IProcessRelauncher
{
    /// <summary>以当前启动器所在路径或应用包重新启动新进程。</summary>
    Process? RelaunchCurrent(IEnumerable<string>? arguments = null);

    /// <summary>按指定目标路径（可执行文件或 macOS .app 目录）启动启动器。</summary>
    Process? LaunchTarget(string targetPath, IEnumerable<string>? arguments = null);
}