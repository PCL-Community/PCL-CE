using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using ICSharpCode.SharpZipLib.Zip;
using PCL.Core.Logging;
using PCL.Core.UI;
using PCL.Core.Utils.Exts;

namespace PCL.Core.IO;

public static partial class Files
{
    public static async Task<bool> ExportAsZipArchiveAsync(
        IEnumerable<string> sourceFiles,
        string dialogTitle,
        string defaultFileName,
        string fileFilter,
        string defaultDirectory,
        string tempDirPrefix,
        CancellationToken cancellationToken = default)
    {
        var tempDirName = $"{tempDirPrefix}.tmp";
        var selectedPath = await SystemDialogs.SelectSaveFileAsync(
            dialogTitle,
            defaultFileName,
            fileFilter,
            defaultDirectory,
            cancellationToken);

        if (string.IsNullOrEmpty(selectedPath)) return false;

        try
        {
            Directory.CreateDirectory(tempDirName);

            if (File.Exists(selectedPath))
            {
                File.Delete(selectedPath);
                LogWrapper.Info("Files", $"删除已有文件：{selectedPath}");
            }

            await using var fileStream = new FileStream(
                selectedPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                4096,
                true);
            await using var zipStream = new ZipOutputStream(fileStream);
            foreach (var item in sourceFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var itemFileName = Path.GetFileName(item);
                var tempPath = Path.Combine(tempDirName, itemFileName);

                await CopyFileAsync(item, tempPath, cancellationToken);
                await using (var sourceStream = new FileStream(
                                 tempPath,
                                 FileMode.Open,
                                 FileAccess.Read,
                                 FileShare.Read,
                                 4096,
                                 true))
                {
                    var entry = new ZipEntry(itemFileName);
                    await zipStream.PutNextEntryAsync(entry, cancellationToken);
                    await sourceStream.CopyToAsync(zipStream, cancellationToken);
                }

                File.Delete(tempPath);
            }

            await zipStream.FinishAsync(cancellationToken);
            LogWrapper.Info("Files", $"导出 Zip 成功：{selectedPath}");

            return true;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Log", "导出 Zip 失败");
            return false;
        }
        finally
        {
            if (Directory.Exists(tempDirName))
            {
                Directory.Delete(tempDirName, true);
                LogWrapper.Debug("Log", $"清理临时文件夹：{tempDirName}");
            }
        }
    }

    /// <summary>
    /// 尝试根据文件后缀名判断文件种类并解压，支持 zip、gz、tar、tar.gz 和 bzip2。 会尝试将 jar 文件以 zip
    /// 方式解压。不会清空目标目录，但会创建不存在的目录。
    /// </summary>
    /// <param name="compressFilePath">压缩文件路径</param>
    /// <param name="destDirectory">目标解压目录</param>
    /// <param name="progressIncrementHandler">进度更新回调，接收 0.0 到 1.0 的进度值</param>
    /// <param name="cancellationToken">取消操作的令牌</param>
    /// <returns>异步任务。</returns>
    /// <exception cref="ArgumentNullException">
    /// 当 <paramref name="compressFilePath" /> 或
    /// <paramref name="destDirectory" /> 为 null 或空时抛出
    /// </exception>
    /// <exception cref="NotSupportedException">当文件格式不受支持时抛出</exception>
    public static async Task ExtractFileAsync(
        string? compressFilePath,
        string? destDirectory,
        Action<double>? progressIncrementHandler = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(compressFilePath))
        {
            LogWrapper.Error(new ArgumentNullException(nameof(compressFilePath)), "压缩文件路径为空");
            return;
        }

        if (string.IsNullOrEmpty(destDirectory))
        {
            LogWrapper.Error(new ArgumentNullException(nameof(destDirectory)), "目标目录路径为空");
            return;
        }

        try
        {
            using var destination = new ExtractionDirectory(destDirectory);

            if (compressFilePath.EndsWithF(".gz") || compressFilePath.EndsWithF(".tgz"))
                await _ExtractGZipAsync(
                        compressFilePath,
                        destination,
                        progressIncrementHandler,
                        cancellationToken)
                    .ConfigureAwait(false);
            else if (compressFilePath.EndsWithF(".bz2"))
                await _ExtractBZip2Async(
                        compressFilePath,
                        destination,
                        progressIncrementHandler,
                        cancellationToken)
                    .ConfigureAwait(false);
            else if (compressFilePath.EndsWithF(".tar"))
                await _ExtractTarAsync(
                        compressFilePath,
                        destination,
                        progressIncrementHandler,
                        cancellationToken)
                    .ConfigureAwait(false);
            else if (compressFilePath.EndsWithF(".zip") || compressFilePath.EndsWithF(".jar"))
                await _ExtractZipAsync(
                        compressFilePath,
                        destination,
                        progressIncrementHandler,
                        cancellationToken)
                    .ConfigureAwait(false);
            else
                throw new NotSupportedException("不支持的压缩文件格式");
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, $"解压文件 {compressFilePath} 失败");
            throw;
        }
    }

    /// <summary>异步解压 GZip 文件（包括 .gz、.tgz 和 .tar.gz）。</summary>
    private static async Task _ExtractGZipAsync(
        string compressFilePath,
        ExtractionDirectory destination,
        Action<double>? progressIncrementHandler,
        CancellationToken cancellationToken)
    {
        var outputFileName = Path.GetFileName(compressFilePath).ToLower();
        var isTarGZip = outputFileName.EndsWithF(".tar.gz") || outputFileName.EndsWithF(".tgz");

        if (isTarGZip)
            outputFileName = outputFileName
                .Replace(".tar.gz", "")
                .Replace(".tgz", "");
        else if (outputFileName.EndsWithF(".gz"))
            outputFileName = outputFileName.Replace(".gz", "");

        await using FileStream compressedFile = new(
            compressFilePath,
            FileMode.Open,
            FileAccess.Read);
        await using GZipInputStream gzipStream = new(compressedFile);

        if (isTarGZip)
        {
            // 处理 .tgz / .tar.gz 文件
            await using TarInputStream tarStream = new(gzipStream, Encoding.UTF8);

            await _ExtractTarStreamAsync(
                    tarStream,
                    compressedFile,
                    true,
                    destination,
                    progressIncrementHandler,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            // 处理普通 .gz 文件
            await using var outputStream = destination.CreateFile(outputFileName);

            await gzipStream
                .CopyToAsync(outputStream, cancellationToken)
                .ConfigureAwait(false);

            progressIncrementHandler?.Invoke(1.0);
        }
    }

    /// <summary>异步解压 BZip2 文件。</summary>
    private static async Task _ExtractBZip2Async(
        string compressFilePath,
        ExtractionDirectory destination,
        Action<double>? progressIncrementHandler,
        CancellationToken cancellationToken)
    {
        var outputFileName = Path
            .GetFileName(compressFilePath)
            .ToLower()
            .Replace(".bz2", "");

        await using FileStream compressedFile = new(
            compressFilePath,
            FileMode.Open,
            FileAccess.Read);
        await using BZip2InputStream bzip2Stream = new(compressedFile);
        await using var outputStream = destination.CreateFile(outputFileName);

        await bzip2Stream
            .CopyToAsync(outputStream, cancellationToken)
            .ConfigureAwait(false);

        progressIncrementHandler?.Invoke(1.0);
    }

    /// <summary>异步解压 Tar 文件。</summary>
    private static async Task _ExtractTarAsync(
        string compressFilePath,
        ExtractionDirectory destination,
        Action<double>? progressIncrementHandler,
        CancellationToken cancellationToken)
    {
        await using FileStream compressedFile = new(
            compressFilePath,
            FileMode.Open,
            FileAccess.Read);
        await using TarInputStream tarStream = new(compressedFile, Encoding.UTF8);

        await _ExtractTarStreamAsync(
                tarStream,
                compressedFile,
                false,
                destination,
                progressIncrementHandler,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static long _GetTarLength(FileStream source, bool isGZip)
    {
        if (!isGZip) return source.Length;

        // GZip 尾部的 ISIZE 只记录解压长度的低 32 位。
        Span<byte> size = stackalloc byte[sizeof(uint)];
        if (source.Length < size.Length
            || RandomAccess.Read(source.SafeFileHandle, size, source.Length - size.Length)
            != size.Length)
            return 0;
        return BinaryPrimitives.ReadUInt32LittleEndian(size);
    }

    private static async Task _ExtractTarStreamAsync(
        TarInputStream tarStream,
        FileStream source,
        bool isGZip,
        ExtractionDirectory destination,
        Action<double>? progressIncrementHandler,
        CancellationToken cancellationToken)
    {
        var length = progressIncrementHandler is null ? 0 : _GetTarLength(source, isGZip);
        long processed = 0;
        while (await tarStream.GetNextEntryAsync(cancellationToken).ConfigureAwait(false) is
               { } entry)
        {
            if (entry.IsDirectory)
                destination.CreateDirectory(entry.Name);
            else
            {
                await using var output = destination.CreateFile(entry.Name);
                await tarStream
                    .CopyEntryContentsAsync(output, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (progressIncrementHandler is null) continue;
            const int block = TarBuffer.BlockSize;
            processed += block + (entry.Size + block - 1) / block * block;
            var progress = Math.Min(0.99d, (double)source.Position / source.Length);
            if (processed < length)
                progress = Math.Min(progress, (double)processed / length);
            progressIncrementHandler(progress);
        }

        progressIncrementHandler?.Invoke(1d);
    }

    public static string GetExtractionPath(string destDirectory, string entryName)
    {
        var relative = entryName.Replace('\\', '/');
        var windows = Path.DirectorySeparatorChar == '\\';
        if (relative.Length == 0
            || relative.Contains('\0')
            || Path.IsPathRooted(relative)
            || (relative is [var drive, ':', '/', ..] && char.IsAsciiLetter(drive))
            || (windows && relative.Contains(':'))
            || relative
                .Split('/')
                .Any(part =>
                    part == ".."
                    || (windows && part != "." && (part.EndsWith(' ') || part.EndsWith('.')))))
            throw new InvalidDataException($"无效的解压路径：{entryName}");

        var root = ExtractionDirectory.NormalizeRoot(destDirectory);
        var path = Path.GetFullPath(relative, root);
        if (!IsPathWithinDirectory(path, root))
            throw new InvalidDataException($"解压路径超出目标目录：{entryName}");

        for (var current = Path.TrimEndingDirectorySeparator(path);
             current != null;
             current = Path.GetDirectoryName(current))
            if (new FileInfo(current).LinkTarget is not null)
                throw new InvalidDataException($"解压路径包含符号链接：{entryName}");

        return path;
    }

    /// <summary>异步解压 Zip 文件（包括 .zip 和 .jar）。</summary>
    private static async Task _ExtractZipAsync(
        string compressFilePath,
        ExtractionDirectory destination,
        Action<double>? progressIncrementHandler,
        CancellationToken cancellationToken)
    {
        using ZipFile zipFile = new(compressFilePath);

        var totalEntries = zipFile.Count;
        long currentEntry = 0;

        foreach (ZipEntry entry in zipFile)
        {
            if (entry.IsDirectory)
            {
                destination.CreateDirectory(entry.Name);
                continue;
            }

            await using var zipStream = zipFile.GetInputStream(entry);
            await using var outputStream = destination.CreateFile(entry.Name);

            await zipStream
                .CopyToAsync(outputStream, cancellationToken)
                .ConfigureAwait(false);

            currentEntry++;
            progressIncrementHandler?.Invoke((double)currentEntry / totalEntries);
        }
    }
}