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
        using var target = new ExtractionDirectory(GetNativesDirectory(instance));
        using var javaTarget = new ExtractionDirectory(target.GetPath("java"));
        target.CreateDirectory("jna");
        target.CreateDirectory("lwjgl");
        target.CreateDirectory("netty");
        var allowed = ApplicationRuntime.Current.Platform.Capabilities.NativeLibraryExtensions;
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in libraries.Where(library => library.IsNative))
            _ExtractArchive(library, target, javaTarget, allowed, extracted, log);

        _Cleanup(target, extracted, log);
        _Cleanup(javaTarget, extracted, log);
    }

    private static void _ExtractArchive(
        LibraryPlan library,
        ExtractionDirectory target,
        ExtractionDirectory javaTarget,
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

                if (!Files.IsSafeRelativePath(entry.FullName))
                {
                    log?.Invoke($"拒绝越界的 Natives 条目：{entry.FullName}");
                    continue;
                }

                var fileName = Path.GetFileName(entry.FullName.Replace('\\', '/'));
                extracted.Add(fileName);
                ExtractTo(target, fileName, entry);
                ExtractTo(javaTarget, fileName, entry);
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

        void ExtractTo(ExtractionDirectory directory, string name, ZipArchiveEntry entry)
        {
            FileInfo? file = null;
            FileStream output;
            try
            {
                file = new FileInfo(directory.GetPath(name));
                if (file.Exists && file.Length == entry.Length)
                    return;
                output = directory.CreateFile(name);
            }
            catch (UnauthorizedAccessException ex) when (file?.Exists == true)
            {
                log?.Invoke($"写入 Natives 文件失败，跳过：{file.FullName}（{ex.Message}）");
                return;
            }
            catch (InvalidDataException ex)
            {
                throw new IOException(ex.Message, ex);
            }

            using (output)
            using (var source = entry.Open())
                source.CopyTo(output);
            log?.Invoke($"已解压 Natives：{file.FullName}");
        }

        static bool IsAllowedExtension(ReadOnlySpan<char> extension, IReadOnlyList<string> allowed)
        {
            foreach (var t in allowed)
                if (extension.Equals(t, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }
    }

    private static void _Cleanup(
        ExtractionDirectory target,
        HashSet<string> keep,
        Action<string>? log)
    {
        foreach (var file in Directory.EnumerateFiles(target.FullName))
        {
            var name = Path.GetFileName(file);
            if (keep.Contains(name))
                continue;
            try
            {
                target.DeleteFile(name);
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