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
        Directory.CreateDirectory(target);
        var allowed = ApplicationRuntime.Current.Platform.Capabilities.NativeLibraryExtensions;
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in libraries.Where(library => library.IsNative))
            _ExtractArchive(library, target, allowed, extracted, log);

        _Cleanup(target, extracted, log);
    }

    private static void _ExtractArchive(
        LibraryPlan library,
        string target,
        IReadOnlyList<string> allowedExtensions,
        HashSet<string> extracted,
        Action<string>? log)
    {
        try
        {
            using var stream = new FileStream(
                library.LocalPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith('/'))
                    continue;

                var extension = Path.GetExtension(entry.FullName);
                if (!allowedExtensions.Contains(
                        extension,
                        StringComparer.OrdinalIgnoreCase))
                    continue;

                var fileName = Path.GetFileName(entry.FullName);
                if (string.IsNullOrEmpty(fileName))
                    continue;

                var path = Path.GetFullPath(Path.Combine(target, fileName));
                if (!Files.IsPathWithinDirectory(path, target))
                {
                    log?.Invoke($"拒绝越界的 Natives 条目：{entry.FullName}");
                    continue;
                }

                extracted.Add(path);
                var info = new FileInfo(path);
                if (info.Exists && info.Length == entry.Length)
                    continue;

                try
                {
                    if (info.Exists) File.Delete(path);
                }
                catch (UnauthorizedAccessException ex)
                {
                    log?.Invoke($"删除旧 Natives 文件失败，跳过：{path}（{ex.Message}）");
                    continue;
                }

                using var source = entry.Open();
                Files.WriteAllStream(path, source);
                log?.Invoke($"已解压 Natives：{path}");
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