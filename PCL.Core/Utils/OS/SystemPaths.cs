using System;
using System.IO;
using PCL.Core.Platform;

namespace PCL.Core.Utils.OS;

public static class SystemPaths
{
    /// <summary>
    /// 系统盘符：Windows 上形如 "C:\"，其他平台为 "/"。
    /// </summary>
    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "区分 Windows 盘符和 Unix 根目录。")]
    public static string DriveLetter { get; } =
        OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory)! : "/";
}