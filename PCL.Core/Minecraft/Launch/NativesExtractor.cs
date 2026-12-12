using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Platform;
using PCL.Core.Utils.Exts;
using PCL.Core.Utils.OS;

namespace PCL.Core.Minecraft.Launch;

/// <summary>解压 Minecraft Natives。</summary>
public sealed class NativesExtractor
{
    public static string GetNativesDirectory(MinecraftInstance instance)
    {
        var candidate = Path.Combine(instance.Directory, instance.Name + "-natives");
        if (SystemInfo.IsGBKEncoding || candidate.IsASCII())
            return candidate;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var fallback = Path.Combine(appData, ".minecraft", "bin", "natives");
        if (fallback.IsASCII())
            return fallback;

        return ApplicationRuntime.GetService<IPlatformPathService>()?.GetFallbackNativesDirectory()
            ?? Path.Combine(Paths.Temp, "natives");
    }

    public static void Extract(
        MinecraftInstance instance,
        IReadOnlyList<LibraryPlan> libraries,
        Action<string>? log = null)
    {
        var target = GetNativesDirectory(instance);
        var javaTarget = Path.Combine(target, "java");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(javaTarget);
        Directory.CreateDirectory(Path.Combine(target, "jna"));
        Directory.CreateDirectory(Path.Combine(target, "lwjgl"));
        Directory.CreateDirectory(Path.Combine(target, "netty"));
        var allowed = ApplicationRuntime.Current.Platform.Capabilities.NativeLibraryExtensions;
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in libraries.Where(library => library.IsNative))
            _ExtractArchive(library, target, javaTarget, allowed, extracted, log);

        _Cleanup(target, extracted, log);
        _Cleanup(javaTarget, extracted, log);
    }

    private static void _ExtractArchive(
        LibraryPlan library,
        string target,
        string javaTarget,
        IReadOnlyList<string> allowedExtensions,
        HashSet<string> extracted,
        Action<string>? log)
    {
        try
        {
            using var stream = File.OpenRead(library.LocalPath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            foreach (var entry in archive.Entries)
            {
                var fullName = entry.FullName.AsSpan();
                if (fullName is [.., '/']
                    || !IsAllowedExtension(Path.GetExtension(fullName), allowedExtensions))
                    continue;

                if (Path.GetFileName(entry.FullName) is not { Length: > 0 } fileName)
                    continue;

                var path = Path.GetFullPath(Path.Combine(target, fileName));
                if (!Files.IsPathWithinDirectory(path, target))
                {
                    log?.Invoke($"拒绝越界的 Natives 条目：{entry.FullName}");
                    continue;
                }

                var javaPath = Path.Combine(javaTarget, fileName);
                extracted.Add(path);
                extracted.Add(javaPath);

                try
                {
                    if (new FileInfo(path) is var info
                        && (!info.Exists || info.Length != entry.Length))
                    {
                        if (info.Exists)
                            File.Delete(path);

                        using var source = entry.Open();
                        Files.WriteAllStream(path, source);
                        log?.Invoke($"已解压 Natives：{path}");
                    }

                    if (new FileInfo(javaPath) is not { Exists: true, Length: var javaLen }
                        || javaLen != entry.Length)
                    {
                        Directory.CreateDirectory(javaTarget);
                        File.Copy(path, javaPath, true);
                        log?.Invoke($"已复制 Natives 到 java 目录：{javaPath}");
                    }
                }
                catch (UnauthorizedAccessException ex)
                {
                    log?.Invoke($"写入 Natives 文件失败，跳过：{path}（{ex.Message}）");
                }
            }
        }
        catch (InvalidDataException ex)
        {
            LogWrapper.Warn(ex, "Launch", $"Natives 压缩包损坏：{library.LocalPath}");
            try
            {
                File.Delete(library.LocalPath);
            }
            catch
            {
                // 忽略删除失败。
            }

            throw new InvalidDataException($"Natives 文件损坏：{library.LocalPath}", ex);
        }

        return;

        static bool IsAllowedExtension(ReadOnlySpan<char> extension, IReadOnlyList<string> allowed)
        {
            foreach (var t in allowed)
                if (extension.Equals(t, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }
    }

    private static void _Cleanup(string target, HashSet<string> keep, Action<string>? log)
    {
        foreach (var file in Directory.EnumerateFiles(target))
        {
            if (keep.Contains(file))
                continue;
            try
            {
                File.Delete(file);
                log?.Invoke($"已清理旧 Natives：{file}");
            }
            catch (UnauthorizedAccessException)
            {
                log?.Invoke($"旧 Natives 文件被占用，跳过：{file}");
                return;
            }
        }
    }
}