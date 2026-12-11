using System;
using System.IO;
using PCL.Core.IO;

namespace PCL.Core.Minecraft.Instance;

/// <summary>将 Maven 坐标转换为相对路径或 libraries 下的完整路径。</summary>
public static class MavenPathResolver
{
    public static string GetRelativePath(string mavenId)
    {
        var parts = mavenId.Split(':');
        if (parts.Length < 3)
            throw new FormatException($"无效的 Maven 坐标：{mavenId}");

        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        string fileName;

        if (parts.Length >= 4)
        {
            if (parts[2] is "jar" or "zip" or "pom")
            {
                var extension = parts[2];
                version = parts[3];
                fileName = $"{artifact}-{version}.{extension}";
            }
            else
            {
                fileName = $"{artifact}-{parts[2]}-{parts[3]}.jar";
                version = parts[2];
            }
        }
        else
        {
            fileName = $"{artifact}-{version}.jar";
        }

        return Path.Combine(group, artifact, version, fileName);
    }

    public static string GetLibraryPath(string librariesRoot, string mavenId)
    {
        return Path.Combine(librariesRoot, GetRelativePath(mavenId));
    }

    public static string GetArtifactPath(string librariesRoot, string artifactPath)
    {
        if (string.IsNullOrWhiteSpace(artifactPath))
            throw new ArgumentException("支持库路径为空", nameof(artifactPath));
        if (Path.IsPathRooted(artifactPath))
            throw new IOException($"支持库路径不能是绝对路径：{artifactPath}");

        var root = Path.GetFullPath(librariesRoot);
        var full = Path.GetFullPath(
            Path.Combine(root, artifactPath.Replace('/', Path.DirectorySeparatorChar)));
        return !Files.IsPathWithinDirectory(full, root)
            ? throw new IOException($"支持库路径越界：{artifactPath}")
            : full;
    }
}