using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.IO.Net;

namespace PCL.Core.Updates;

public enum MirrorChyanState
{
    Idle,
    Downloaded,
    Expired,
    Invalid,
    QuotaExceeded,
    NotAvailable
}

public sealed partial class UpdateArtifactDownloader
{
    public static MirrorChyanState MirrorChyanStatus { get; private set; }
    public static event Action? MirrorChyanStatusChanged;

    public static bool SetMirrorChyanKey(string key)
    {
        if (!Config.Update.MirrorChyanKeyConfig.SetValue(key.Trim(), forceNewValue: true))
            return false;
        _SetMirrorChyanStatus(MirrorChyanState.Idle);
        return true;
    }

    private static void _SetMirrorChyanStatus(MirrorChyanState status)
    {
        MirrorChyanStatus = status;
        MirrorChyanStatusChanged?.Invoke();
    }

    private async Task<bool> _TryMirrorChyanAsync(
        UpdateReleaseInfo release,
        UpdateTarget target,
        string outputPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (target is not
            {
                Platform: "windows", InstallMode: UpdateInstallMode.SingleFile,
                Arch: "x64" or "arm64"
            }
            || release.Channel is not ("stable" or "beta")
            || release.AssetFormat != ApiV3AssetFormats.SingleFile
            || release.Files is not { Count: > 0 } files)
            return false;

        var configuration = release.Channel == "stable" ? "Release" : "Beta";
        var arch = target.Arch == "x64" ? "x64" : "ARM64";
        var name = $"PCL2_CE_{configuration}_windows_{arch}.zip";
        var archive = files.Where(f => f.Publish && f.Name == name).Take(2).ToArray();
        if (archive.Length != 1) return false;

        var zipPath = outputPath + ".zip";
        try
        {
            var key = mirrorChyanKey is null ? Config.Update.MirrorChyanKey : mirrorChyanKey();
            if (string.IsNullOrWhiteSpace(key)) return false;

            var file = archive[0];
            var (url, state) = await _GetMirrorChyanUrlAsync(
                    key,
                    release,
                    file,
                    target.Arch,
                    cancellationToken)
                .ConfigureAwait(false);
            if (url is null)
            {
                _SetMirrorChyanStatus(state);
                return false;
            }

            await _DownloadFromMirrorsAsync(
                    [url],
                    zipPath,
                    file.Bytes,
                    file.Sha256,
                    progress,
                    0.85d,
                    cancellationToken,
                    true)
                .ConfigureAwait(false);
            await using var zip = await ZipFile.OpenReadAsync(zipPath, cancellationToken);
            var exe = zip.Entries.Single(e => e.FullName == "PCL.Launcher.exe");
            if (exe.Length != release.AssetSize)
                throw new InvalidDataException();
            await using (var input = await exe.OpenAsync(cancellationToken).ConfigureAwait(false))
            await using (
                var output = new FileStream(
                    outputPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    true))
            {
                var buffer = new byte[81920];
                var remaining = release.AssetSize;
                int count;
                while ((count = await input
                           .ReadAsync(buffer, cancellationToken)
                           .ConfigureAwait(false))
                       != 0)
                {
                    remaining -= count;
                    if (remaining < 0) throw new InvalidDataException();
                    await output
                        .WriteAsync(buffer.AsMemory(0, count), cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await VerifyFileHashAndSizeAsync(
                    outputPath,
                    release.AssetSha256,
                    release.AssetSize,
                    cancellationToken)
                .ConfigureAwait(false);
            _SetMirrorChyanStatus(MirrorChyanState.Downloaded);
            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            _TryDeleteFile(outputPath);
            _SetMirrorChyanStatus(MirrorChyanState.NotAvailable);
            return false;
        }
        finally
        {
            _TryDeleteFile(zipPath);
        }
    }

    private async Task<(string? Url, MirrorChyanState Status)> _GetMirrorChyanUrlAsync(
        string key,
        UpdateReleaseInfo release,
        ApiV3ReleaseFile file,
        string arch,
        CancellationToken cancellationToken)
    {
        const string endpoint = "https://mirrorchyan.com/api/resources/PCL2-CE/latest";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var client = httpClientFactory?.Invoke() ?? NetworkService.GetClient("mirrorchyan");
        var query =
            $"?current_version=&os=win&arch={arch}&channel={release.Channel}&cdk={Uri.EscapeDataString(key)}";
        using var response = await client
            .GetAsync(
                endpoint + query,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token)
            .ConfigureAwait(false);
        await response
            .Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token)
            .ConfigureAwait(false);
        using var body = JsonDocument.Parse(
            await response
                .Content.ReadAsByteArrayAsync(timeout.Token)
                .ConfigureAwait(false));
        var code = body.RootElement.GetProperty("code").GetInt32();
        if (code != 0 || !response.IsSuccessStatusCode)
            return (null, code switch
            {
                7001 => MirrorChyanState.Expired,
                7002 or 7004 or 7005 => MirrorChyanState.Invalid,
                7003 => MirrorChyanState.QuotaExceeded,
                _ => MirrorChyanState.NotAvailable
            });

        var data = body.RootElement.GetProperty("data");
        var version = data.GetProperty("version_name").GetString();
        if ((version != release.VersionName && version != "v" + release.VersionName)
            || (data.TryGetProperty("os", out var os) && os.GetString() != "win")
            || (data.TryGetProperty("channel", out var ch) && ch.GetString() != release.Channel)
            || (data.TryGetProperty("arch", out var cpu) && cpu.GetString() != arch)
            || !string.Equals(
                data.GetProperty("sha256").GetString(),
                file.Sha256,
                StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(data.GetProperty("url").GetString(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0)
            return (null, MirrorChyanState.NotAvailable);
        return (uri.AbsoluteUri, MirrorChyanState.Idle);
    }
}