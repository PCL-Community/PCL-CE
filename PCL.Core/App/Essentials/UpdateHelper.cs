using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.Updates;

namespace PCL.Core.App.Essentials;

/// <summary>跨平台原子文件 / 目录 / macOS 应用包替换与回滚助手。</summary>
public static class UpdateHelper
{
    private const int DefaultRetryCount = 15;
    private static readonly TimeSpan _RetryDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>按作业清单执行对应安装模式的替换并在出错时自动回滚。</summary>
    public static Exception? ApplyJob(UpdateJobManifest job)
    {
        ArgumentNullException.ThrowIfNull(job);

        return job.InstallMode switch
        {
            nameof(UpdateInstallMode.SingleFile) => ReplaceSingleFile(
                job.StagedPath,
                job.TargetPath),
            nameof(UpdateInstallMode.Directory) => ReplaceDirectory(job.StagedPath, job.TargetPath),
            nameof(UpdateInstallMode.MacAppBundle) => ReplaceMacAppBundle(
                job.StagedPath,
                job.TargetPath),
            _ => new NotSupportedException($"不支持的更新安装模式：{job.InstallMode}")
        };
    }

    /// <summary>单文件替换（主要用于 Windows Portable 单文件 .exe）：备份 → 替换 → 失败回滚。</summary>
    public static Exception? ReplaceSingleFile(string sourceFile, string targetFile)
    {
        var source = Path.GetFullPath(sourceFile);
        var target = Path.GetFullPath(targetFile);
        var backup =
            $"{target}.bak.{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}";

        Exception? failure = null;
        var movedToBackup = false;

        try
        {
            if (!File.Exists(source))
                throw new FileNotFoundException("找不到暂存更新文件", source);

            if (File.Exists(target))
            {
                _ExecuteWithRetry(() => File.Move(target, backup, true));
                movedToBackup = true;
            }

            var targetDir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);

            _ExecuteWithRetry(() => File.Copy(source, target, true));
            if (!File.Exists(target))
                throw new FileNotFoundException("复制更新文件到目标路径失败", target);

            _EnsureExecutableIfPosix(target);
        }
        catch (Exception ex)
        {
            failure = ex;
            if (movedToBackup && File.Exists(backup))
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(backup, target, true);
                }
                catch (Exception rollbackError)
                {
                    failure = new AggregateException(
                        $"恢复旧版本失败，备份保留在 {backup}",
                        ex,
                        rollbackError);
                }
        }
        finally
        {
            if (failure is null && File.Exists(backup)) _TryDeleteFile(backup);
        }

        return failure;
    }

    /// <summary>保留旧签名以便向后兼容旧版命令行触发的单文件更新。</summary>
    public static Exception? Replace(string source, string target)
    {
        return ReplaceSingleFile(source, target);
    }

    /// <summary>
    /// 多文件目录替换（Linux <c>tar.gz</c>）： 基于 <c>.install-manifest.json</c>
    /// 仅替换/清理启动器自身文件，绝不触碰同目录下的用户数据目录。
    /// </summary>
    public static Exception? ReplaceDirectory(string stagedDir, string targetDir)
    {
        var sourceRoot = Path.GetFullPath(stagedDir);
        var targetRoot = Path.GetFullPath(targetDir);
        var parentDir = Path.GetDirectoryName(targetRoot) ?? Path.GetTempPath();
        var backupRoot = Path.Combine(
            parentDir,
            $".pcl-ce-update-bak-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}");

        var backedUpRelativePaths = new List<string>();
        var createdRelativePaths = new List<string>();
        var rollbackErrors = new List<Exception>();
        Exception? failure = null;

        try
        {
            if (!Directory.Exists(sourceRoot))
                throw new DirectoryNotFoundException($"找不到暂存更新目录：{sourceRoot}");

            Directory.CreateDirectory(targetRoot);
            Directory.CreateDirectory(backupRoot);

            var oldManifestFiles = _ReadInstallManifestFiles(targetRoot);
            var newFiles = Directory
                .EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(sourceRoot, path))
                .ToList();

            if (File.Exists(Path.Combine(sourceRoot, InstallManifest.FileName)))
            {
                var packaged = new HashSet<string>(
                    _ReadInstallManifestFiles(sourceRoot),
                    StringComparer.Ordinal);
                packaged.Remove(InstallManifest.FileName);
                if (!packaged.Contains("PCL.Launcher"))
                    throw new InvalidDataException("更新包安装清单缺少启动器入口或无法读取");

                packaged.Add(InstallManifest.FileName);
                newFiles.RemoveAll(path => !packaged.Contains(path.Replace('\\', '/')));
                if (newFiles.Count != packaged.Count)
                    throw new InvalidDataException("更新包缺少安装清单中的文件");
            }

            HashSet<string> filesToBackup =
            [
                with(StringComparer.Ordinal),
                .. newFiles,
                .. oldManifestFiles,
                InstallManifest.FileName
            ];

            // 1. 备份将要覆盖或移除的旧应用文件（不碰用户文件）
            foreach (var relPath in filesToBackup)
            {
                var targetFile = Path.GetFullPath(Path.Combine(targetRoot, relPath));
                if (!Files.IsPathWithinDirectory(targetFile, targetRoot)
                    || !File.Exists(targetFile))
                    continue;

                var backupFile = Path.GetFullPath(Path.Combine(backupRoot, relPath));
                var backupParent = Path.GetDirectoryName(backupFile);
                if (!string.IsNullOrEmpty(backupParent))
                    Directory.CreateDirectory(backupParent);

                _ExecuteWithRetry(() => File.Move(targetFile, backupFile, true));
                backedUpRelativePaths.Add(relPath);
            }

            // 2. 写入新版本全部应用文件
            foreach (var relPath in newFiles)
            {
                var srcFile = Path.GetFullPath(Path.Combine(sourceRoot, relPath));
                var dstFile = Path.GetFullPath(Path.Combine(targetRoot, relPath));
                if (!Files.IsPathWithinDirectory(dstFile, targetRoot))
                    throw new InvalidDataException($"更新文件相对路径越界：{relPath}");

                var dstParent = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstParent))
                    Directory.CreateDirectory(dstParent);

                createdRelativePaths.Add(relPath);
                _ExecuteWithRetry(() => File.Copy(srcFile, dstFile, true));
                _CopyPosixModeIfApplicable(srcFile, dstFile);
            }

            // 3. 确保 .install-manifest.json 存在，供下一次更新精准清理
            var manifestPath = Path.Combine(targetRoot, InstallManifest.FileName);
            if (!File.Exists(manifestPath))
            {
                var manifest = new InstallManifest
                {
                    Files = newFiles
                        .Where(f => !string.Equals(
                            f,
                            InstallManifest.FileName,
                            StringComparison.Ordinal))
                        .Select(f => f.Replace('\\', '/'))
                        .OrderBy(f => f, StringComparer.Ordinal)
                        .ToArray()
                };
                createdRelativePaths.Add(InstallManifest.FileName);
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
            }

            _EnsureExecutableIfPosix(Path.Combine(targetRoot, "PCL.Launcher"));
        }
        catch (Exception ex)
        {
            failure = ex;
            foreach (var dstFile in createdRelativePaths
                         .Select(relPath => Path.GetFullPath(Path.Combine(targetRoot, relPath)))
                         .Where(dstFile => Files.IsPathWithinDirectory(dstFile, targetRoot)))
                _TryDeleteFile(dstFile);

            foreach (var relPath in backedUpRelativePaths)
                try
                {
                    var backupFile = Path.GetFullPath(Path.Combine(backupRoot, relPath));
                    var targetFile = Path.GetFullPath(Path.Combine(targetRoot, relPath));
                    var parent = Path.GetDirectoryName(targetFile);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    File.Move(backupFile, targetFile, true);
                }
                catch (Exception rollbackError)
                {
                    rollbackErrors.Add(rollbackError);
                }

            if (rollbackErrors.Count > 0)
                failure = new AggregateException(
                    $"恢复旧版本失败，备份保留在 {backupRoot}",
                    rollbackErrors.Prepend(ex));
        }
        finally
        {
            if (rollbackErrors.Count == 0)
                _TryDeleteDirectory(backupRoot);
        }

        return failure;
    }

    /// <summary>macOS <c>.app</c> 整包原子替换：避免逐文件覆盖破坏 codesign Seal。</summary>
    public static Exception? ReplaceMacAppBundle(string stagedAppBundle, string targetAppBundle)
    {
        var source = Path.GetFullPath(stagedAppBundle);
        var target = Path.GetFullPath(targetAppBundle);
        var parentDir = Path.GetDirectoryName(target)
            ?? throw new InvalidOperationException($"无法确定 macOS 应用包父目录：{target}");

        var siblingNew = Path.Combine(
            parentDir,
            $".{Path.GetFileName(target)}.new.{Guid.NewGuid():N}");
        var backup = Path.Combine(
            parentDir,
            $".{Path.GetFileName(target)}.bak.{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}");

        var movedTargetToBackup = false;
        Exception? failure = null;

        try
        {
            if (UpdateTargetDetector.IsMacAppTranslocated(target))
                throw new InvalidOperationException(
                    "当前应用处于 macOS App Translocation 只读隔离路径，请先将应用移至 /Applications 后再更新");

            if (!Directory.Exists(source)
                || !File.Exists(Path.Combine(source, "Contents", "Info.plist")))
                throw new DirectoryNotFoundException($"找不到有效的暂存 macOS .app 应用包：{source}");

            _CopyDirectoryRecursive(source, siblingNew);

            if (Directory.Exists(target))
            {
                _ExecuteWithRetry(() => Directory.Move(target, backup));
                movedTargetToBackup = true;
            }

            _ExecuteWithRetry(() => Directory.Move(siblingNew, target));
        }
        catch (Exception ex)
        {
            failure = ex;
            if (movedTargetToBackup && Directory.Exists(backup) && !Directory.Exists(target))
                try
                {
                    Directory.Move(backup, target);
                }
                catch (Exception rollbackError)
                {
                    failure = new AggregateException(
                        $"恢复旧版本失败，备份保留在 {backup}",
                        ex,
                        rollbackError);
                }
        }
        finally
        {
            _TryDeleteDirectory(siblingNew);
            if (failure is null)
                _TryDeleteDirectory(backup);
        }

        return failure;
    }

    private static IReadOnlyList<string> _ReadInstallManifestFiles(string targetRoot)
    {
        var manifestPath = Path.Combine(targetRoot, InstallManifest.FileName);
        if (!File.Exists(manifestPath))
            return [];

        try
        {
            var manifest =
                JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(manifestPath));
            return manifest?.Files ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void _CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (
            var dir in Directory.EnumerateDirectories(
                sourceDir,
                "*",
                SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(destinationDir, rel));
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dst = Path.Combine(destinationDir, rel);
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                File.CreateSymbolicLink(dst, info.LinkTarget);
                continue;
            }

            File.Copy(file, dst, true);
            _CopyPosixModeIfApplicable(file, dst);
        }
    }

    private static void _ExecuteWithRetry(Action action)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < DefaultRetryCount; attempt++)
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lastError = ex;
                if (attempt + 1 < DefaultRetryCount) Thread.Sleep(_RetryDelay);
            }

        throw lastError ?? new IOException("文件系统操作重试后仍失败");
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "仅在支持 Unix 文件权限的系统上恢复启动器的执行权限。")]
    private static void _EnsureExecutableIfPosix(string path)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(path))
            return;

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead
                | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead
                | UnixFileMode.OtherExecute);
        }
        catch
        {
            // ignored
        }
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "复制更新文件时，仅在非 Windows 系统上读写 Unix 权限。")]
    private static void _CopyPosixModeIfApplicable(string sourceFile, string destinationFile)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            var mode = File.GetUnixFileMode(sourceFile);
            File.SetUnixFileMode(destinationFile, mode);
        }
        catch
        {
            // ignored
        }
    }

    private static void _TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignored
        }
    }

    private static void _TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch
        {
            // ignored
        }
    }
}