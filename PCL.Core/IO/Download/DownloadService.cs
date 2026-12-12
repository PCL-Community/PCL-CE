using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.IO.Net;
using PCL.Core.Logging;

namespace PCL.Core.IO.Download;

public sealed record DownloadRequest(
    string LocalPath,
    IReadOnlyList<string> Urls,
    FileExpectation? Expectation = null,
    bool UseBrowserUserAgent = false,
    string? DisplayName = null);

public sealed record DownloadProgress(
    string LocalPath,
    long BytesReceived,
    long? TotalBytes,
    double Fraction,
    string? Url = null);

public sealed record DownloadResult(
    string LocalPath,
    bool Success,
    long BytesWritten,
    Exception? Error = null);

public interface IDownloadService
{
    Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>串行下载器，支持多源、Range 续传、重试、临时文件与哈希校验。</summary>
public sealed class DownloadService(HttpClient? client = null) : IDownloadService
{
    private const int MaxAttempts = 3;
    private const int BufferSize = 81920;

    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Urls.Count == 0)
            return new DownloadResult(
                request.LocalPath,
                false,
                0,
                new ArgumentException("没有下载地址", nameof(request)));

        if (request.Expectation?.CanUseExistsFile == true
            && request.Expectation.IsSatisfied(request.LocalPath))
            return new DownloadResult(
                request.LocalPath,
                true,
                new FileInfo(request.LocalPath).Length);

        var directory = Path.GetDirectoryName(Path.GetFullPath(request.LocalPath));
        if (directory is not null) Directory.CreateDirectory(directory);
        var tempPath = request.LocalPath + ".part";
        Exception? lastError = null;

        foreach (var url in request.Urls.Where(url => !string.IsNullOrWhiteSpace(url)).Distinct())
            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var result = await _DownloadFromUrlAsync(
                            request,
                            url,
                            tempPath,
                            progress,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (result)
                        return new DownloadResult(
                            request.LocalPath,
                            true,
                            new FileInfo(request.LocalPath).Length);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    LogWrapper.Warn(ex, "Download", $"下载失败（{attempt}/{MaxAttempts}）：{url}");
                    if (attempt < MaxAttempts)
                        await Task
                            .Delay(TimeSpan.FromMilliseconds(200 * attempt), cancellationToken)
                            .ConfigureAwait(false);
                }
            }

        return new DownloadResult(request.LocalPath, false, 0, lastError);
    }

    private async Task<bool> _DownloadFromUrlAsync(
        DownloadRequest request,
        string url,
        string tempPath,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var existing = File.Exists(tempPath) ? new FileInfo(tempPath).Length : 0L;
        var httpClient = client ?? NetworkService.GetClient();
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, url);
        if (request.UseBrowserUserAgent)
            httpRequest.Headers.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/124.0 Safari/537.36");
        if (existing > 0)
            httpRequest.Headers.Range = new RangeHeaderValue(existing, null);

        using var response = await httpClient
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (existing > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            File.Delete(tempPath);
            return false;
        }

        response.EnsureSuccessStatusCode();
        var resumed = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (!resumed) existing = 0;
        var total = response.Content.Headers.ContentRange?.Length
            ?? (response.Content.Headers.ContentLength is { } length
                ? existing + length
                : null);

        var mode = resumed ? FileMode.Append : FileMode.Create;
        await using (
            var source = await response
                .Content.ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false))
        await using (
            var target = new FileStream(
                tempPath,
                mode,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                true))
        {
            var buffer = new byte[BufferSize];
            var received = existing;
            int read;
            while (
                (read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false))
                > 0)
            {
                await target
                    .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                    .ConfigureAwait(false);
                received += read;
                progress?.Report(
                    new DownloadProgress(
                        request.LocalPath,
                        received,
                        total,
                        total is > 0 ? (double)received / total.Value : 0d,
                        url));
            }
        }

        if (request.Expectation?.Check(tempPath) is { } error)
        {
            File.Delete(tempPath);
            throw new InvalidDataException(error);
        }

        File.Move(tempPath, request.LocalPath, true);
        return true;
    }
}