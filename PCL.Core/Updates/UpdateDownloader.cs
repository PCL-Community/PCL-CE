using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.IO.Net;
using PCL.Core.IO.Net.Http;
using PCL.Core.Logging;
using PCL.Core.Utils.Diff;

namespace PCL.Core.Updates;

public static class UpdateDownloader
{
    // TODO: APIv3 的签名校验和 patch 规则尚未确定。当前只校验 SHA256。
    public static async Task DownloadAsync(
        UpdateArtifact artifact,
        UpdateTarget target,
        string output,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        HttpClient? httpClient = null,
        string? originPath = null,
        string? allowedRoot = null)
    {
        if (allowedRoot is not null
            && !Files.IsPathWithinDirectory(Path.GetFullPath(output), allowedRoot))
            throw new InvalidOperationException("更新输出路径越界");

        var directory = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var patchPath = output + ".patch";

        try
        {
            var patch = false;
            try
            {
                patch = await _TryApplyPatchAsync(
                        artifact,
                        output,
                        patchPath,
                        progress,
                        cancellationToken,
                        httpClient,
                        originPath ?? Basics.ExecutablePath)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogWrapper.Warn("Update", $"应用增量补丁失败（{ex.GetType().Name}），回退到完整下载");
                _TryDelete(output);
            }

            if (patch)
            {
                _EnsureExecutable(output, target);
                progress?.Report(1d);
                return;
            }

            await _DownloadArtifactAsync(
                    artifact,
                    target,
                    output,
                    progress,
                    cancellationToken,
                    httpClient)
                .ConfigureAwait(false);
        }
        finally
        {
            _TryDelete(output + ".download");
            _TryDelete(output + ".candidate");
            _TryDelete(patchPath);
            _TryDeleteDirectory(output + ".extract");
        }
    }

    private static async Task _DownloadArtifactAsync(
        UpdateArtifact artifact,
        UpdateTarget target,
        string output,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        HttpClient? httpClient)
    {
        Exception? lastError = null;
        foreach (var url in artifact.Urls)
        {
            if (string.IsNullOrWhiteSpace(url)) continue;

            var tempPath = output + ".download";
            var candidatePath = output + ".candidate";
            try
            {
                await _DownloadSingleAsync(url, tempPath, progress, cancellationToken, httpClient)
                    .ConfigureAwait(false);

                var expected = artifact.Sha256;
                var tempMatches = string.IsNullOrWhiteSpace(expected)
                    || string.Equals(
                        Files.GetFileSha256(tempPath),
                        expected,
                        StringComparison.OrdinalIgnoreCase);

                if (artifact.Kind == UpdateArtifactKind.ZipSingleFile || _IsZip(tempPath))
                {
                    _ExtractZip(tempPath, candidatePath);
                    _VerifyOutput(candidatePath, expected, tempMatches);
                }
                else if (artifact.Kind == UpdateArtifactKind.TarGz || _IsGZip(tempPath))
                {
                    _ExtractTarGz(tempPath, candidatePath);
                    _VerifyOutput(candidatePath, expected, tempMatches);
                }
                else
                {
                    if (!tempMatches)
                        throw new InvalidDataException("更新文件哈希不匹配");
                    File.Move(tempPath, candidatePath, true);
                }

                _EnsureExecutable(candidatePath, target);
                File.Move(candidatePath, output, true);
                progress?.Report(1d);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = new InvalidOperationException(
                    $"更新文件下载失败（{ex.GetType().Name}）");
                LogWrapper.Warn("Update", $"下载更新文件失败（{ex.GetType().Name}），尝试下一个镜像");
                _TryDelete(tempPath);
                _TryDelete(candidatePath);
                _TryDelete(output);
            }
        }

        throw lastError ?? new InvalidOperationException("更新文件没有可用下载地址");
    }

    private static async Task<bool> _TryApplyPatchAsync(
        UpdateArtifact artifact,
        string output,
        string patchPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        HttpClient? httpClient,
        string originPath)
    {
        if (artifact.Patches.Count == 0)
            return false;

        var currentHash = Files.GetFileSha256(originPath);
        if (string.IsNullOrWhiteSpace(currentHash))
            return false;

        var patch = artifact.Patches.FirstOrDefault(item =>
            string.Equals(item.OldSha256, currentHash, StringComparison.OrdinalIgnoreCase));
        if (patch is null)
            return false;

        Exception? lastError = null;
        foreach (var url in patch.Urls)
        {
            if (string.IsNullOrWhiteSpace(url)) continue;

            try
            {
                await _DownloadSingleAsync(
                        url,
                        patchPath,
                        progress,
                        cancellationToken,
                        httpClient)
                    .ConfigureAwait(false);

                var origin = await Files.ReadAllBytesOrEmptyAsync(originPath, cancellationToken);
                var diff = await Files.ReadAllBytesOrEmptyAsync(patchPath, cancellationToken);
                if (origin.Length == 0 || diff.Length == 0)
                    throw new InvalidDataException("更新补丁或当前程序为空");

                var newFile = await new BsDiff()
                    .ApplyAsync(origin, diff)
                    .ConfigureAwait(false);
                Files.WriteAllBytes(output, newFile);
                _VerifyOutput(output, artifact.Sha256, false);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = new InvalidOperationException(
                    $"应用更新补丁失败（{ex.GetType().Name}）");
                LogWrapper.Warn("Update", $"应用补丁失败（{ex.GetType().Name}），尝试下一个镜像");
                _TryDelete(patchPath);
                _TryDelete(output);
            }
        }

        throw lastError ?? new InvalidOperationException("更新补丁没有可用下载地址");
    }

    private static async Task _DownloadSingleAsync(
        string url,
        string path,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        HttpClient? httpClient)
    {
        using var request = HttpRequest.Create(url);
        using var response = await request
            .SendAsync(
                httpClient ?? NetworkService.GetClient(),
                httpCompletionOption: HttpCompletionOption.ResponseHeadersRead,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response
            .Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var destination = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            true);

        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await destination
                .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            readTotal += read;
            if (total > 0)
                progress?.Report(Math.Clamp((double)readTotal / total * 0.9d, 0d, 0.9d));
        }
    }

    private static void _ExtractZip(string archivePath, string output)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var entry = archive.Entries
                .FirstOrDefault(item =>
                    item.Name.Equals(
                        "PCL.Launcher.exe",
                        StringComparison.OrdinalIgnoreCase))
            ?? archive.Entries.FirstOrDefault(item =>
                item.Name.Equals(
                    "Plain Craft Launcher Community Edition.exe",
                    StringComparison.OrdinalIgnoreCase))
            ?? archive.Entries.FirstOrDefault(item =>
                item.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            ?? archive.Entries.FirstOrDefault(item => !string.IsNullOrEmpty(item.Name))
            ?? throw new InvalidDataException("更新压缩包中没有文件");

        entry.ExtractToFile(output, true);
    }

    private static void _ExtractTarGz(string archivePath, string output)
    {
        var extractDirectory = output + ".extract";
        Directory.CreateDirectory(extractDirectory);
        try
        {
            TarFile.ExtractToDirectory(archivePath, extractDirectory, true);
            var files = Directory
                .EnumerateFiles(extractDirectory, "*", SearchOption.AllDirectories)
                .ToList();
            var file =
                files.FirstOrDefault(item =>
                    Path
                        .GetFileName(item)
                        .Equals("PCL.Launcher", StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(item =>
                    Path
                        .GetFileName(item)
                        .Equals("PCL.Launcher.exe", StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(item =>
                    Path
                        .GetFileName(item)
                        .Equals(
                            "Plain Craft Launcher Community Edition.exe",
                            StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(item => !Path.GetFileName(item).StartsWith('.'))
                ?? throw new InvalidDataException("更新压缩包中没有文件");
            File.Move(file, output, true);
        }
        finally
        {
            _TryDeleteDirectory(extractDirectory);
        }
    }

    private static void _VerifyOutput(string output, string expected, bool sourceMatched)
    {
        if (string.IsNullOrWhiteSpace(expected) || sourceMatched) return;

        var actual = Files.GetFileSha256(output);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新文件哈希不匹配");
    }

    private static bool _IsZip(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadByte() == 0x50 && stream.ReadByte() == 0x4B;
        }
        catch
        {
            return false;
        }
    }

    private static bool _IsGZip(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadByte() == 0x1F && stream.ReadByte() == 0x8B;
        }
        catch
        {
            return false;
        }
    }

    private static void _EnsureExecutable(string path, UpdateTarget target)
    {
        if (target.Os == UpdateOs.Windows) return;
        try
        {
#pragma warning disable CA1416 // 已按 UpdateTarget 选择非 Windows 路径。
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead
                | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead
                | UnixFileMode.OtherExecute);
#pragma warning restore CA1416
        }
        catch (Exception ex) when (
            ex is PlatformNotSupportedException
                or IOException
                or UnauthorizedAccessException)
        {
            // ignored
        }
    }

    private static void _TryDelete(string path)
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