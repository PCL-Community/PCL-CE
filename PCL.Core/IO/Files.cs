using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using PCL.Core.App;
using PCL.Core.Platform;

namespace PCL.Core.IO;

public static partial class Files
{
    internal static bool IsSafeRelativePath(string path)
    {
        return !path.Contains(':')
            && !Path.IsPathRooted(path)
            && path
                .Split('/', '\\')
                .All(part =>
                    !string.IsNullOrWhiteSpace(part)
                    && part is not ("." or "..")
                    && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    [AllowPlatformApi(
        typeof(RuntimeInformation),
        nameof(RuntimeInformation.IsOSPlatform),
        "按宿主系统的路径规则比较文件名。",
        typeof(OSPlatform))]
    public static bool ArePathsEqual(string path1, string path2)
    {
        var fullPath1 = Path
            .GetFullPath(path1)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullPath2 = Path
            .GetFullPath(path2)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        return string.Equals(fullPath1, fullPath2, comparison);
    }

    /// <summary>
    ///     检查指定路径是否在指定文件夹中
    /// </summary>
    /// <param name="childPath">预检查路径</param>
    /// <param name="baseDirectory">应存在文件夹</param>
    /// <returns></returns>
    [AllowPlatformApi(
        typeof(RuntimeInformation),
        nameof(RuntimeInformation.IsOSPlatform),
        "按宿主系统的路径规则判断目录归属。",
        typeof(OSPlatform))]
    public static bool IsPathWithinDirectory(string childPath, string baseDirectory)
    {
        var baseDir = Path.GetFullPath(baseDirectory);
        var child = Path.GetFullPath(childPath);

        return child.StartsWith(
            baseDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal
        );
    }

    /// <summary>
    ///     获取文件的完整路径。
    /// </summary>
    public static string GetFullPath(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return Path.IsPathRooted(filePath)
            ? filePath
            : Path.Combine(Paths.DefaultDirectory, filePath);
    }
}