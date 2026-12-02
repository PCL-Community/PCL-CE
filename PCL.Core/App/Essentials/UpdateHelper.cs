using System;
using System.IO;
using System.Threading;
using PCL.Core.IO;

namespace PCL.Core.App.Essentials;

public static class UpdateHelper
{
    /// <summary>更新启动器（替换文件）。</summary>
    /// <param name="source">用于替换的来源文件路径</param>
    /// <param name="target">目标文件路径</param>
    /// <param name="expectedSha256">可选的目标文件 SHA256</param>
    public static Exception? Replace(
        string source,
        string target,
        string? expectedSha256 = null)
    {
        source = Path.GetFullPath(source);
        target = Path.GetFullPath(target);

        if (Files.ArePathsEqual(source, target))
            return new InvalidOperationException("更新来源与目标不能相同");

        Exception? lastError = null;
        for (var attempt = 0; attempt < 5; attempt++)
            try
            {
                ReplaceOnce(source, target, expectedSha256);
                return null;
            }
            catch (Exception ex) when (
                ex is IOException
                    or UnauthorizedAccessException
                    or TimeoutException)
            {
                lastError = ex;
                Thread.Sleep(200 * (attempt + 1));
            }
            catch (Exception ex)
            {
                return ex;
            }

        return lastError;
    }

    private static void ReplaceOnce(
        string source,
        string target,
        string? expectedSha256)
    {
        if (!File.Exists(source))
            throw new FileNotFoundException("更新来源不存在", source);
        if (!File.Exists(target))
            throw new FileNotFoundException("更新目标不存在", target);

        var backup = $"{target}.bak.{Guid.NewGuid():N}";
        var temp = $"{target}.new.{Guid.NewGuid():N}";
        var backupCreated = false;

        try
        {
            _CopyToFile(source, temp);
            if (expectedSha256 is not null)
                _VerifySha256(temp, expectedSha256);
            _VerifySameLength(source, temp);

            File.Copy(target, backup);
            backupCreated = true;
            _VerifySameLength(target, backup);

            File.Delete(target);
            if (expectedSha256 is not null)
                _VerifySha256(temp, expectedSha256);
            File.Move(temp, target, true);
            _VerifySameLength(source, target);
            if (expectedSha256 is not null)
                _VerifySha256(target, expectedSha256);
            _TryPreserveUnixMode(source, target);
        }
        catch
        {
            if (backupCreated && File.Exists(backup))
                _RestoreBackup(backup, target);

            throw;
        }
        finally
        {
            _TryDelete(temp);
            // backup 保留到新版本成功启动后，由 UpdateService 清理。
        }
    }

    private static void _CopyToFile(string source, string destination)
    {
        using var input = new FileStream(
            source,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.SequentialScan);
        using var output = new FileStream(
            destination,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.WriteThrough);

        input.CopyTo(output);
        output.Flush(true);
    }

    private static void _RestoreBackup(string backup, string target)
    {
        try
        {
            if (File.Exists(target))
                File.Delete(target);
            File.Copy(backup, target);
            _TryPreserveUnixMode(backup, target);
        }
        catch
        {
            // 恢复失败时保留 backup，下一次启动仍可人工恢复。
        }
    }

    private static void _VerifySameLength(string left, string right)
    {
        if (new FileInfo(left).Length != new FileInfo(right).Length)
            throw new InvalidDataException("更新文件长度不匹配");
    }

    private static void _VerifySha256(string path, string expected)
    {
        var actual = Files.GetFileSha256(path);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新文件 SHA256 不匹配");
    }

    private static void _TryPreserveUnixMode(string source, string target)
    {
        try
        {
#pragma warning disable CA1416 // 运行时通过 PlatformNotSupportedException 回退。
            File.SetUnixFileMode(target, File.GetUnixFileMode(source));
#pragma warning restore CA1416
        }
        catch (Exception ex) when (
            ex is PlatformNotSupportedException
                or IOException
                or UnauthorizedAccessException)
        {
        }
    }

    private static void _TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignored
        }
    }
}