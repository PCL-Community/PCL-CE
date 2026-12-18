using System;
using System.IO;
using System.Linq;
using PCL.Core.IO;

namespace PCL.Core.Minecraft.Instance;

/// <summary>将 Maven 坐标转换为相对路径或 libraries 下的完整路径。</summary>
public static class MavenPathResolver
{
    public static string GetRelativePath(string mavenId)
    {
        if (mavenId.Split(':') is not
            [
                var groupPart,
                var artifact,
                var third,
                .. var rest
            ] parts)
            throw new FormatException($"无效的 Maven 坐标：{mavenId}");

        var group = groupPart.Replace('.', '/');
        if (!Files.IsSafeRelativePath(group))
            throw new FormatException($"无效的 Maven 组名：{groupPart}");

        if (parts.Any(static part =>
                part.AsSpan().ContainsAny('/', '\\') || !Files.IsSafeRelativePath(part)))
            throw new FormatException($"无效的 Maven 坐标：{mavenId}");

        var (version, fileName) = (third, rest) switch
        {
            ("jar" or "zip" or "pom", [var ver, ..])
                => (ver, $"{artifact}-{ver}.{third}"),
            (_, [var classifier, ..])
                => (third, $"{artifact}-{third}-{classifier}.jar"),
            _
                => (third, $"{artifact}-{third}.jar")
        };

        return Path.Combine(group, artifact, version, fileName);
    }

    public static string GetLibraryPath(string librariesRoot, string mavenId)
    {
        return GetArtifactPath(librariesRoot, GetRelativePath(mavenId));
    }

    public static string GetArtifactPath(string librariesRoot, string artifactPath)
    {
        if (string.IsNullOrWhiteSpace(artifactPath))
            throw new ArgumentException("支持库路径为空", nameof(artifactPath));

        if (!Files.IsSafeRelativePath(artifactPath))
            throw new IOException($"无效的支持库相对路径：{artifactPath}");

        var root = Path.GetFullPath(librariesRoot);
        return Path.GetFullPath(artifactPath, root) is var full
            && Files.IsPathWithinDirectory(full, root)
                ? full
                : throw new IOException($"支持库路径越界：{artifactPath}");
    }
}