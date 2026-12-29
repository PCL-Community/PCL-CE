using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.IO.Net;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Utils.Diff;

namespace PCL.Core.Updates;

/// <summary>已完成下载、SHA-256 校验与安全解包的暂存产物结果。</summary>
public sealed record StagedUpdateArtifact(
    string StagingRoot,
    string StagedPath,
    string StagedExecutablePath);

/// <summary>APIv3 更新产物下载、增量补丁（仅单文件匹配时）、SHA-256 流式校验与跨平台安全解包器。</summary>
public sealed partial class UpdateArtifactDownloader(
    Func<HttpClient>? httpClientFactory = null,
    TimeProvider? timeProvider = null,
    Func<string>? mirrorChyanKey = null)
{
    private static readonly TimeSpan _ReadTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<HttpClient> _httpClientFactory =
        httpClientFactory ?? (() => NetworkService.GetClient());

    public async Task<StagedUpdateArtifact> DownloadAndStageAsync(
        UpdateReleaseInfo release,
        UpdateTarget target,
        string? stagingParentDirectory = null,
        string? currentExecutablePath = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(target);
        cancellationToken.ThrowIfCancellationRequested();

        var parentDir = string.IsNullOrWhiteSpace(stagingParentDirectory)
            ? Path.Combine(Paths.Temp, "Update")
            : stagingParentDirectory;
        var stagingRoot = Path.Combine(parentDir, $"{release.DeploymentId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingRoot);

        var archiveName = _SanitizeFileName(
            string.IsNullOrWhiteSpace(release.AssetFileName)
                ? "update.bin"
                : release.AssetFileName);
        var downloadedPath = Path.Combine(stagingRoot, archiveName);

        try
        {
            var patched = await _TryApplySingleFilePatchAsync(
                    release,
                    target,
                    currentExecutablePath ?? Basics.ExecutablePath,
                    downloadedPath,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!patched
                && !await _TryMirrorChyanAsync(
                        release,
                        target,
                        downloadedPath,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false))
                await _DownloadFullAssetAsync(
                        release,
                        downloadedPath,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false);

            progress?.Report(0.95d);
            cancellationToken.ThrowIfCancellationRequested();

            var staged = StageVerifiedArtifact(
                downloadedPath,
                stagingRoot,
                release.AssetFormat,
                target,
                cancellationToken);

            progress?.Report(1d);
            cancellationToken.ThrowIfCancellationRequested();
            return staged;
        }
        catch
        {
            _TryDeleteDirectory(stagingRoot);
            throw;
        }
    }

    private async Task<bool> _TryApplySingleFilePatchAsync(
        UpdateReleaseInfo release,
        UpdateTarget target,
        string currentExecutablePath,
        string outputPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (target.InstallMode != UpdateInstallMode.SingleFile
            || !string.Equals(
                release.AssetFormat,
                ApiV3AssetFormats.SingleFile,
                StringComparison.OrdinalIgnoreCase)
            || release.Patches.Count == 0
            || !File.Exists(currentExecutablePath))
            return false;

        string currentSha256;
        try
        {
            currentSha256 = await ComputeSha256Async(currentExecutablePath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var patch = release.Patches.FirstOrDefault(p =>
            string.Equals(p.BaseSha256, currentSha256, StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                p.TargetSha256,
                release.AssetSha256,
                StringComparison.OrdinalIgnoreCase)
            && p.Urls.Count > 0);
        if (patch is null)
            return false;

        var patchPath = outputPath + ".patch";
        try
        {
            await _DownloadFromMirrorsAsync(
                    patch.Urls,
                    patchPath,
                    patch.Size,
                    patch.Sha256,
                    progress,
                    0.85d,
                    cancellationToken)
                .ConfigureAwait(false);

            var baseBytes = await File
                .ReadAllBytesAsync(currentExecutablePath, cancellationToken)
                .ConfigureAwait(false);
            var patchBytes = await File
                .ReadAllBytesAsync(patchPath, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var patchedBytes =
                await new BsDiff().ApplyAsync(baseBytes, patchBytes).ConfigureAwait(false);
            await File
                .WriteAllBytesAsync(outputPath, patchedBytes, cancellationToken)
                .ConfigureAwait(false);

            await VerifyFileHashAndSizeAsync(
                    outputPath,
                    release.AssetSha256,
                    release.AssetSize,
                    cancellationToken)
                .ConfigureAwait(false);
            LogWrapper.Info("Update", $"增量补丁应用成功：{patch.Name}");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWrapper.Warn(ex, "Update", $"应用增量补丁失败（{patch.Name}），自动回退到完整下载");
            _TryDeleteFile(outputPath);
            return false;
        }
        finally
        {
            _TryDeleteFile(patchPath);
        }
    }

    internal async Task DownloadInstallerAsync(
        ApiV3ReleaseFile installer,
        string destinationPath,
        IProgress<double> progress,
        CancellationToken token)
    {
        if (installer.Url is null) throw new InvalidDataException("缺少安装包下载地址");
        await _DownloadFromMirrorsAsync(
                [installer.Url],
                destinationPath,
                installer.Bytes,
                installer.Sha256,
                progress,
                1,
                token)
            .ConfigureAwait(false);
    }

    private async Task _DownloadFullAssetAsync(
        UpdateReleaseInfo release,
        string outputPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (release.Downloads.Count == 0)
            throw new InvalidOperationException("更新清单没有可用的下载地址");

        await _DownloadFromMirrorsAsync(
                release.Downloads,
                outputPath,
                release.AssetSize,
                release.AssetSha256,
                progress,
                0.90d,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task _DownloadFromMirrorsAsync(
        IReadOnlyList<string> urls,
        string destinationPath,
        long expectedSize,
        string expectedSha256,
        IProgress<double>? progress,
        double progressScale,
        CancellationToken cancellationToken,
        bool privateDownload = false)
    {
        Exception? failure = null;
        var client = _httpClientFactory();
        var buffer = new byte[81920];

        foreach (var url in urls)
        {
            if (string.IsNullOrWhiteSpace(url)
                || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    $"PCL-Community/PCL-CE/{Basics.VersionName} (pclc.cc)");

                using var response = await client
                    .SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength is { } length && length != expectedSize)
                    throw new InvalidDataException("镜像返回的文件大小与清单不符");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await response
                    .Content.ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using var output = new FileStream(
                    destinationPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    true);

                long readTotal = 0;
                using var idle = new CancellationTokenSource(
                    _ReadTimeout,
                    timeProvider ?? TimeProvider.System);
                using var read = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    idle.Token);
                while (true)
                {
                    idle.CancelAfter(_ReadTimeout);
                    int bytesRead;
                    try
                    {
                        bytesRead = await input.ReadAsync(buffer, read.Token).ConfigureAwait(false);
                    }
                    catch (IOException ex)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        throw new HttpRequestException("读取更新镜像数据失败", ex);
                    }

                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (bytesRead == 0) break;

                    readTotal += bytesRead;
                    if (readTotal > expectedSize)
                        throw new InvalidDataException("镜像返回的文件超过清单大小");
                    hash.AppendData(buffer, 0, bytesRead);
                    await output
                        .WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken)
                        .ConfigureAwait(false);
                    progress?.Report(progressScale * readTotal / expectedSize);
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                var actualSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
                if (readTotal != expectedSize
                    || !actualSha256.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("镜像返回的文件与更新清单不符");
                return;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                       && ex is HttpRequestException
                                           or HttpIOException
                                           or OperationCanceledException
                                           or InvalidDataException
                                           or UriFormatException)
            {
                if (failure is not InvalidDataException) failure = ex;
                if (!privateDownload)
                    LogWrapper.Debug(ex, "Update", "从镜像下载更新失败，尝试下一镜像");
                _TryDeleteFile(destinationPath);
            }
        }

        throw new InvalidOperationException("所有更新下载镜像均失败", failure);
    }

    public static StagedUpdateArtifact StageVerifiedArtifact(
        string downloadedPath,
        string stagingRoot,
        string assetFormat,
        UpdateTarget target,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extractDir = Path.Combine(stagingRoot, "extracted");

        switch (target.InstallMode)
        {
            case UpdateInstallMode.SingleFile:
            {
                if (string.Equals(
                        assetFormat,
                        ApiV3AssetFormats.SingleFile,
                        StringComparison.OrdinalIgnoreCase))
                {
                    _EnsureExecutableBit(downloadedPath, target.Platform);
                    return new StagedUpdateArtifact(stagingRoot, downloadedPath, downloadedPath);
                }

                if (!string.Equals(
                        assetFormat,
                        ApiV3AssetFormats.Zip,
                        StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException($"SingleFile 模式不支持资产格式：{assetFormat}");

                _ExtractZipSafely(downloadedPath, extractDir, cancellationToken);
                var exePath = _LocateSingleExecutable(extractDir, target.Platform);
                _EnsureExecutableBit(exePath, target.Platform);
                return new StagedUpdateArtifact(stagingRoot, exePath, exePath);
            }

            case UpdateInstallMode.Directory:
            {
                if (string.Equals(
                        assetFormat,
                        ApiV3AssetFormats.TarGz,
                        StringComparison.OrdinalIgnoreCase)
                    || downloadedPath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
                    || downloadedPath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
                    _ExtractTarGzSafely(downloadedPath, extractDir, cancellationToken);
                else if (string.Equals(
                             assetFormat,
                             ApiV3AssetFormats.Zip,
                             StringComparison.OrdinalIgnoreCase)
                         || downloadedPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    _ExtractZipSafely(downloadedPath, extractDir, cancellationToken);
                else
                    throw new NotSupportedException($"Directory 模式不支持资产格式：{assetFormat}");

                var payloadRoot = _UnwrapSingleTopLevelDirectory(extractDir);
                var exePath = _LocateDirectoryLauncherExecutable(payloadRoot, target.Platform);
                _EnsureExecutableBit(exePath, target.Platform);
                return new StagedUpdateArtifact(stagingRoot, payloadRoot, exePath);
            }

            case UpdateInstallMode.MacAppBundle:
            {
                if (string.Equals(
                        assetFormat,
                        ApiV3AssetFormats.TarGz,
                        StringComparison.OrdinalIgnoreCase))
                    _ExtractTarGzSafely(downloadedPath, extractDir, cancellationToken);
                else if (string.Equals(
                             assetFormat,
                             ApiV3AssetFormats.Zip,
                             StringComparison.OrdinalIgnoreCase))
                    _ExtractZipSafely(downloadedPath, extractDir, cancellationToken);
                else
                    throw new NotSupportedException($"MacAppBundle 模式不支持资产格式：{assetFormat}");

                var appBundleDir = _LocateMacAppBundle(extractDir);
                var exePath = Path.Combine(appBundleDir, "Contents", "MacOS", "PCL.Launcher");
                if (!File.Exists(exePath))
                    throw new InvalidDataException($"macOS 更新包缺少入口可执行文件：{exePath}");

                _EnsureExecutableBit(exePath, target.Platform);
                return new StagedUpdateArtifact(stagingRoot, appBundleDir, exePath);
            }

            default:
                throw new NotSupportedException($"当前安装模式不支持应用内解包：{target.InstallMode}");
        }
    }

    internal static bool MatchesStagedArtifact(
        StagedUpdateArtifact pending,
        UpdateReleaseInfo release,
        UpdateTarget target)
    {
        try
        {
            var direct = release.AssetFormat == ApiV3AssetFormats.SingleFile;
            var source = direct
                ? pending.StagedPath
                : Path.Combine(pending.StagingRoot, _SanitizeFileName(release.AssetFileName));
            var file = new FileInfo(source);
            if (!file.Exists || file.LinkTarget is not null || file.Length != release.AssetSize)
                return false;

            using var input = file.OpenRead();
            var hash = Convert.ToHexStringLower(SHA256.HashData(input));
            if (!hash.Equals(release.AssetSha256, StringComparison.OrdinalIgnoreCase))
                return false;
            if (direct) return target.InstallMode == UpdateInstallMode.SingleFile;

            var extracted = Path.Combine(pending.StagingRoot, "extracted");
            var files = new Dictionary<string, FileSystemInfo>(StringComparer.Ordinal);
            var root = new DirectoryInfo(extracted);
            if (root.LinkTarget is not null) return false;
            Collect(root);
            input.Position = 0;
            if (release.AssetFormat == ApiV3AssetFormats.TarGz)
            {
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var tar = new TarReader(gzip);
                while (tar.GetNextEntry() is { } entry)
                {
                    if (entry.EntryType == TarEntryType.Directory) continue;
                    if (entry.EntryType == TarEntryType.SymbolicLink)
                    {
                        if (!files.Remove(Resolve(entry.Name), out var link)
                            || link.LinkTarget != entry.LinkName) return false;
                    }
                    else if (!Matches(entry.Name, entry.Length, entry.DataStream))
                    {
                        return false;
                    }
                }
            }
            else if (release.AssetFormat == ApiV3AssetFormats.Zip)
            {
                using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    using var content = entry.Open();
                    if (!Matches(entry.FullName, entry.Length, content)) return false;
                }
            }
            else
            {
                return false;
            }

            if (files.Count != 0) return false;
            var payloadRoot = target.InstallMode switch
            {
                UpdateInstallMode.Directory => _UnwrapSingleTopLevelDirectory(extracted),
                UpdateInstallMode.MacAppBundle => _LocateMacAppBundle(extracted),
                _ => _LocateSingleExecutable(extracted, target.Platform)
            };
            var executable = target.InstallMode switch
            {
                UpdateInstallMode.Directory => _LocateDirectoryLauncherExecutable(
                    payloadRoot,
                    target.Platform),
                UpdateInstallMode.MacAppBundle => Path.Combine(
                    payloadRoot,
                    "Contents",
                    "MacOS",
                    "PCL.Launcher"),
                _ => payloadRoot
            };
            return Files.ArePathsEqual(pending.StagedPath, payloadRoot)
                && Files.ArePathsEqual(pending.StagedExecutablePath, executable);

            void Collect(DirectoryInfo directory)
            {
                foreach (var child in directory.EnumerateFileSystemInfos())
                    if (child is DirectoryInfo folder && folder.LinkTarget is null)
                        Collect(folder);
                    else
                        files.Add(child.FullName, child);
            }

            string Resolve(string name)
            {
                return Path.GetFullPath(
                    Path.Combine(extracted, name.Replace('\\', '/').TrimStart('/')));
            }

            bool Matches(string name, long length, Stream? content)
            {
                if (!files.Remove(Resolve(name), out var item)
                    || item is not FileInfo { LinkTarget: null } actual
                    || actual.Length != length) return false;
                if (length == 0) return true;
                using var local = actual.OpenRead();
                return content is not null
                    && SHA256.HashData(content).AsSpan().SequenceEqual(SHA256.HashData(local));
            }
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidDataException
                                       or UnauthorizedAccessException
                                       or ArgumentException)
        {
            LogWrapper.Debug(ex, "Update", "无法验证暂存更新文件");
            return false;
        }
    }

    public static async Task VerifyFileHashAndSizeAsync(
        string filePath,
        string expectedSha256,
        long expectedSize,
        CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists)
            throw new FileNotFoundException("找不到已下载的更新文件", filePath);

        if (expectedSize > 0 && info.Length != expectedSize)
            throw new InvalidDataException(
                $"更新文件大小不匹配：期望 {expectedSize} 字节，实际 {info.Length} 字节");

        var actualSha256 =
            await ComputeSha256Async(filePath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actualSha256, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"更新文件 SHA-256 校验失败：期望 {expectedSha256}，实际 {actualSha256}");
    }

    public static async Task<string> ComputeSha256Async(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static void _ExtractZipSafely(
        string zipPath,
        string destinationDir,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDest = Path.GetFullPath(destinationDir);

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entryName = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(entryName))
                continue;

            var targetPath = Path.GetFullPath(Path.Combine(fullDest, entryName));
            if (!Files.IsPathWithinDirectory(targetPath, fullDest))
                throw new InvalidDataException($"检测到 ZIP 路径穿越条目：{entry.FullName}");

            if (entryName.EndsWith('/'))
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            var parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            entry.ExtractToFile(targetPath, true);
        }
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "解压更新包时，仅在非 Windows 系统上还原 tar 条目的 Unix 权限。")]
    private static void _ExtractTarGzSafely(
        string tarGzPath,
        string destinationDir,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDest = Path.GetFullPath(destinationDir);

        using var fileStream = File.OpenRead(tarGzPath);
        using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);
        using var tarReader = new TarReader(gzipStream);

        while (tarReader.GetNextEntry() is { } entry)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entryName = entry.Name.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(entryName) || entryName == ".")
                continue;

            var targetPath = Path.GetFullPath(Path.Combine(fullDest, entryName));
            if (!Files.IsPathWithinDirectory(targetPath, fullDest))
                throw new InvalidDataException($"检测到 TAR 路径穿越条目：{entry.Name}");

            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(targetPath);
                    break;
                case TarEntryType.RegularFile:
                case TarEntryType.V7RegularFile:
                {
                    var parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    entry.ExtractToFile(targetPath, true);
                    if (!OperatingSystem.IsWindows() && entry.Mode != UnixFileMode.None)
                        try
                        {
                            File.SetUnixFileMode(targetPath, entry.Mode);
                        }
                        catch
                        {
                            // ignore on filesystems that don't support POSIX modes
                        }

                    break;
                }
                case TarEntryType.SymbolicLink:
                {
                    if (string.IsNullOrWhiteSpace(entry.LinkName))
                        continue;

                    var linkParent = Path.GetDirectoryName(targetPath) ?? fullDest;
                    var resolvedLink = Path.GetFullPath(Path.Combine(linkParent, entry.LinkName));
                    if (!Files.IsPathWithinDirectory(resolvedLink, fullDest))
                        throw new InvalidDataException(
                            $"检测到 TAR 越界符号链接：{entry.Name} -> {entry.LinkName}");

                    Directory.CreateDirectory(linkParent);
                    if (File.Exists(targetPath)) File.Delete(targetPath);
                    File.CreateSymbolicLink(targetPath, entry.LinkName);
                    break;
                }
            }
        }
    }

    private static string _UnwrapSingleTopLevelDirectory(string extractDir)
    {
        var entries = Directory.GetFileSystemEntries(extractDir);
        return entries.Length == 1 && Directory.Exists(entries[0]) ? entries[0] : extractDir;
    }

    private static string _LocateSingleExecutable(string extractDir, string platform)
    {
        var searchPattern = platform == "windows" ? "*.exe" : "*";
        var candidates = Directory
            .EnumerateFiles(extractDir, searchPattern, SearchOption.AllDirectories)
            .OrderByDescending(path => string.Equals(
                Path.GetFileName(path),
                platform == "windows" ? "PCL.Launcher.exe" : "PCL.Launcher",
                StringComparison.OrdinalIgnoreCase))
            .ToList();
        return candidates.Count == 0
            ? throw new InvalidDataException("更新压缩包中未找到启动器可执行文件")
            : candidates[0];
    }

    private static string _LocateDirectoryLauncherExecutable(string payloadRoot, string platform)
    {
        var expectedName = platform == "windows" ? "PCL.Launcher.exe" : "PCL.Launcher";
        var direct = Path.Combine(payloadRoot, expectedName);
        return File.Exists(direct)
            ? direct
            : throw new InvalidDataException($"更新目录包中缺少启动器可执行文件：{expectedName}");
    }

    private static string _LocateMacAppBundle(string extractDir)
    {
        var bundle = Directory
            .EnumerateDirectories(extractDir, "*.app", SearchOption.AllDirectories)
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "Contents", "Info.plist")));

        return bundle ?? throw new InvalidDataException("macOS 更新包中未找到有效的 .app 应用包");
    }

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "仅在支持 Unix 文件权限的系统上设置更新文件的执行权限。")]
    private static void _EnsureExecutableBit(string path, string platform)
    {
        if (OperatingSystem.IsWindows() || platform == "windows" || !File.Exists(path))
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

    private static string _SanitizeFileName(string name)
    {
        var fileName = Path.GetFileName(name);
        return string.IsNullOrWhiteSpace(fileName) ? "update.bin" : fileName;
    }

    private static void _TryDeleteFile(string path)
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

    private static void _TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // ignored
        }
    }
}